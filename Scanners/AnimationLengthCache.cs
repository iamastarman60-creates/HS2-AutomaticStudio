using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Scanners
{
    public sealed class ClipMeasure
    {
        public float Length;
        public int Frames;
        public bool Loop;

        public bool IsPose => Frames <= 2 || Length < 0.07f || (!Loop && Length <= 0.5f);

        public string Display => IsPose
            ? "pose"
            : Length.ToString("0.0", CultureInfo.InvariantCulture) + "s";
    }

    internal static class AnimationLengthCache
    {
        private static readonly Dictionary<string, ClipMeasure> ByKey = new Dictionary<string, ClipMeasure>(StringComparer.Ordinal);
        private static bool _loaded;
        private static bool _dirty;
        private static float _nextSave;

        public static bool Measuring { get; private set; }
        public static int Done { get; private set; }
        public static int Total { get; private set; }

        private static string FilePath => Path.Combine(Paths.ConfigPath, "AutomaticStudio.animations.lengths.txt");
        private static string BrowserFilePath => Path.Combine(Paths.ConfigPath, "HS2StudioBrowser.animations.lengths.txt");

        public static ClipMeasure Get(string key)
        {
            EnsureLoaded();
            return key != null && ByKey.TryGetValue(key, out var m) ? m : null;
        }

        public static void Set(string key, ClipMeasure m)
        {
            if (key == null || m == null) return;
            EnsureLoaded();
            ByKey[key] = m;
            _dirty = true;
        }

        public static void Tick()
        {
            if (!_dirty || Time.unscaledTime < _nextSave) return;
            _nextSave = Time.unscaledTime + 3f;
            Save();
        }

        public static void Flush()
        {
            if (_dirty) Save();
        }

        public static ClipMeasure ReadFromAnimator(Animator animator)
        {
            if (animator == null || animator.runtimeAnimatorController == null) return null;
            var clips = animator.GetCurrentAnimatorClipInfo(0);
            if (clips == null || clips.Length == 0) return null;

            AnimationClip longest = null;
            for (int i = 0; i < clips.Length; i++)
            {
                var clip = clips[i].clip;
                if (clip != null && (longest == null || clip.length > longest.length))
                    longest = clip;
            }
            if (longest == null) return null;

            var state = animator.GetCurrentAnimatorStateInfo(0);
            return new ClipMeasure
            {
                Length = longest.length,
                Frames = Mathf.Max(1, Mathf.RoundToInt(longest.length * Mathf.Max(1f, longest.frameRate))),
                Loop = state.loop || longest.isLooping
            };
        }

        public static IEnumerator MeasureAll(List<AnimationEntry> entries)
        {
            EnsureLoaded();
            var todo = entries.Where(e => e.LoadInfo != null && !ByKey.ContainsKey(e.StableKey)).ToList();
            if (todo.Count == 0 || Measuring) yield break;

            Measuring = true;
            Done = 0;
            Total = todo.Count;

            var go = new GameObject("AutomaticStudio_AnimProbe") { hideFlags = HideFlags.HideAndDontSave };
            var animator = go.AddComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var clock = Stopwatch.StartNew();

            foreach (var group in todo.GroupBy(e => ControllerKey(e.LoadInfo)))
            {
                var info = group.First().LoadInfo;
                RuntimeAnimatorController rac = null;
                try
                {
                    rac = CommonLib.LoadAsset<RuntimeAnimatorController>(info.bundlePath, info.fileName, false, info.manifest);
                    if (rac != null && info is Info.HAnimeLoadInfo h && h.overrideFile != null && h.overrideFile.Check)
                    {
                        var over = CommonLib.LoadAsset<RuntimeAnimatorController>(h.overrideFile.bundlePath, h.overrideFile.fileName);
                        if (over != null) rac = Illusion.Utils.Animator.SetupAnimatorOverrideController(rac, over);
                        AssetBundleManager.UnloadAssetBundle(h.overrideFile.bundlePath, true);
                    }
                }
                catch { }

                if (rac != null)
                {
                    animator.runtimeAnimatorController = rac;
                    foreach (var entry in group)
                    {
                        try
                        {
                            animator.Play(entry.LoadInfo.clip, 0, 0f);
                            animator.Update(0f);
                            var m = ReadFromAnimator(animator);
                            if (m != null)
                            {
                                ByKey[entry.StableKey] = m;
                                _dirty = true;
                            }
                        }
                        catch { }
                        Done++;
                    }
                    animator.runtimeAnimatorController = null;
                }
                else
                {
                    Done += group.Count();
                }

                try { AssetBundleManager.UnloadAssetBundle(info.bundlePath, true); }
                catch { }

                if (clock.ElapsedMilliseconds > 4)
                {
                    yield return null;
                    clock.Reset();
                    clock.Start();
                }
            }

            UnityEngine.Object.Destroy(go);
            Measuring = false;
            Save();
            Plugin.Log?.LogInfo($"Measured {Done} animation clip lengths.");
        }

        private static string ControllerKey(Info.AnimeLoadInfo i)
        {
            var over = i is Info.HAnimeLoadInfo h && h.overrideFile != null && h.overrideFile.Check
                ? h.overrideFile.bundlePath + "|" + h.overrideFile.fileName
                : "";
            return i.bundlePath + "|" + i.fileName + "|" + over;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            // Import HS2StudioBrowser cache first if user already has it, then overlay our own cache.
            LoadFile(BrowserFilePath);
            LoadFile(FilePath);
        }

        private static void LoadFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    var p = line.Split('\t');
                    if (p.Length < 4) continue;
                    if (!float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var len)) continue;
                    if (!int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames)) continue;
                    ByKey[p[0]] = new ClipMeasure { Length = len, Frames = frames, Loop = p[3] == "1" };
                }
            }
            catch { }
        }

        private static void Save()
        {
            _dirty = false;
            try
            {
                var lines = new List<string> { "# AutomaticStudio animation lengths: key<tab>seconds<tab>frames<tab>loops" };
                lines.AddRange(ByKey.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
                    kv.Key + "\t" +
                    kv.Value.Length.ToString("0.###", CultureInfo.InvariantCulture) + "\t" +
                    kv.Value.Frames.ToString(CultureInfo.InvariantCulture) + "\t" +
                    (kv.Value.Loop ? "1" : "0")));
                File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Failed to save animation lengths: " + ex.Message);
            }
        }
    }
}