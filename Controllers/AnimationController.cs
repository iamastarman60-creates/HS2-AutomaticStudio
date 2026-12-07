using System;
using System.Linq;
using AutomaticStudio.Core;
using AutomaticStudio.Data;
using AutomaticStudio.Scanners;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Controllers
{
    internal sealed class AnimationController
    {
        public bool PlayAnimation(OCIChar c, AnimationEntry entry, float speed, bool forceLoop, out ClipMeasure measured, out string status)
        {
            measured = null;
            if (c == null || c.charInfo == null)
            {
                status = "Select a valid character first.";
                return false;
            }
            if (entry == null)
            {
                status = "No animation selected.";
                return false;
            }

            try
            {
                StudioReflect.DisableFkIk(c);
                c.LoadAnime(entry.Group, entry.Category, entry.No);
                c.animeSpeed = speed;
                if (c.charAnimeCtrl != null)
                {
                    c.charAnimeCtrl.isForceLoop = forceLoop;
                    measured = AnimationLengthCache.ReadFromAnimator(c.charAnimeCtrl.animator);
                    if (measured != null && AnimationLengthCache.Get(entry.StableKey) == null)
                        AnimationLengthCache.Set(entry.StableKey, measured);
                }

                string lenText = measured != null ? $" ({measured.Display})" : "";
                status = $"Playing: {entry.Name}{lenText}";
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"AnimationController.PlayAnimation failed: {ex.Message}");
                status = "Animation load error: " + ex.Message;
                return false;
            }
        }

        public bool PlaySequenceAction(OCIChar c, SequenceAction act, StudioScanner scanner, float effectiveSpeed, out ClipMeasure measured)
        {
            measured = null;
            if (c == null || c.charInfo == null || act == null) return false;

            ResolveAnimIds(act, scanner, out int group, out int category, out int no, out _);

            try
            {
                StudioReflect.DisableFkIk(c);

                bool sameLoaded = c.oiCharInfo?.animeInfo != null &&
                                  c.oiCharInfo.animeInfo.group == group &&
                                  c.oiCharInfo.animeInfo.category == category &&
                                  c.oiCharInfo.animeInfo.no == no;

                c.LoadAnime(group, category, no);
                if (sameLoaded)
                    c.RestartAnime();

                c.animeSpeed = effectiveSpeed;

                if (c.charAnimeCtrl != null)
                {
                    bool shouldLoop = act.AnimForceLoop || act.DurationMode == DurationMode.CustomDuration;
                    c.charAnimeCtrl.isForceLoop = shouldLoop;

                    measured = AnimationLengthCache.ReadFromAnimator(c.charAnimeCtrl.animator);
                    // Only cache if never measured before — prevents mid-playback duration shifts & false Re-bake alerts
                    if (measured != null && !string.IsNullOrEmpty(act.AnimationKey) && AnimationLengthCache.Get(act.AnimationKey) == null)
                        AnimationLengthCache.Set(act.AnimationKey, measured);
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"AnimationController.PlaySequenceAction failed: {ex.Message}");
                return false;
            }
        }

        public void SeekToActionTime(OCIChar c, SequenceAction act, StudioScanner scanner, float elapsedSeconds, float fallbackDuration)
        {
            if (c?.charAnimeCtrl?.animator == null || act == null) return;
            try
            {
                var anim = c.charAnimeCtrl.animator;
                ResolveAnimIds(act, scanner, out _, out _, out _, out var loadInfo);

                var cached = AnimationLengthCache.Get(act.AnimationKey);
                float clipLen = cached != null && !cached.IsPose && cached.Length > 0.05f
                    ? cached.Length
                    : Mathf.Max(0.1f, fallbackDuration);

                float rawNorm = (Mathf.Max(0f, elapsedSeconds) * Mathf.Max(0.1f, act.AnimSpeed)) / clipLen;
                bool shouldLoop = act.AnimForceLoop || act.DurationMode == DurationMode.CustomDuration || (cached != null && cached.Loop);
                float norm = shouldLoop ? Mathf.Repeat(rawNorm, 1f) : Mathf.Clamp(rawNorm, 0f, 0.999f);

                if (loadInfo != null && !string.IsNullOrEmpty(loadInfo.clip))
                {
                    int stateHash = Animator.StringToHash(loadInfo.clip);
                    if (anim.HasState(0, stateHash))
                    {
                        anim.Play(stateHash, 0, norm);
                        anim.Update(0f);
                        return;
                    }
                }

                anim.Update(0f);
                var st = anim.GetCurrentAnimatorStateInfo(0);
                if (st.fullPathHash != 0)
                {
                    anim.Play(st.fullPathHash, 0, norm);
                    anim.Update(0f);
                }
            }
            catch { }
        }

        public void SetSpeed(OCIChar c, float speed)
        {
            if (c == null) return;
            if (Mathf.Abs(c.animeSpeed - speed) > 0.001f)
                c.animeSpeed = speed;
        }

        public void SetForceLoop(OCIChar c, bool loop)
        {
            if (c?.charAnimeCtrl == null) return;
            c.charAnimeCtrl.isForceLoop = loop;
        }

        public void Restart(OCIChar c)
        {
            if (c == null) return;
            try { c.RestartAnime(); }
            catch { }
        }

        private static void ResolveAnimIds(SequenceAction act, StudioScanner scanner, out int group, out int category, out int no, out Info.AnimeLoadInfo loadInfo)
        {
            group = act.AnimGroup;
            category = act.AnimCategory;
            no = act.AnimNo;
            loadInfo = null;

            if (!string.IsNullOrEmpty(act.AnimationKey) && scanner != null)
            {
                var found = scanner.Animations.FirstOrDefault(a => string.Equals(a.StableKey, act.AnimationKey, StringComparison.Ordinal));
                if (found != null)
                {
                    group = found.Group;
                    category = found.Category;
                    no = found.No;
                    loadInfo = found.LoadInfo;
                    return;
                }
            }

            if (Info.Instance?.dicAnimeLoadInfo != null &&
                Info.Instance.dicAnimeLoadInfo.TryGetValue(group, out var cats) &&
                cats.TryGetValue(category, out var anims))
            {
                anims.TryGetValue(no, out loadInfo);
            }
        }
    }
}