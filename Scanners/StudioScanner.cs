using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using AutomaticStudio.Core;
using BepInEx;
using KKAPI.Studio;
using Studio;

namespace AutomaticStudio.Scanners
{
    public sealed class AnimationEntry
    {
        public string StableKey;
        public string GroupName;
        public string CategoryName;
        public string Name;
        public string Source;
        public int Group;
        public int Category;
        public int No;
        public Info.AnimeLoadInfo LoadInfo;
    }

    public sealed class PoseEntry
    {
        public string Name;
        public string FilePath;
        public string Folder;
        public int Sex;
    }

    public sealed class SceneCharacterEntry
    {
        public int ObjectKey;
        public string Name;
        public OCIChar Char;
    }

    public sealed class SceneLightEntry
    {
        public int ObjectKey;
        public string Name;
        public OCILight Light;
    }

    public sealed class StudioScanner
    {
        private static readonly byte[] PoseTagBytes = Encoding.UTF8.GetBytes("【pose】");
        private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        public List<AnimationEntry> Animations { get; } = new List<AnimationEntry>();
        public List<string> AnimationGroups { get; } = new List<string>();
        public List<PoseEntry> Poses { get; } = new List<PoseEntry>();
        public List<string> PoseFolders { get; } = new List<string>();
        public List<SceneCharacterEntry> Characters { get; } = new List<SceneCharacterEntry>();
        public List<SceneLightEntry> Lights { get; } = new List<SceneLightEntry>();

        private int _lastObjectSignature = -1;

        public void RefreshAll()
        {
            RefreshSceneObjects();
            if (Animations.Count == 0) ScanAnimations();
            ScanPoses();
        }

        /// <summary>Automatically syncs characters/lights whenever anything is added or deleted in Studio.</summary>
        public bool SyncSceneIfChanged()
        {
            if (!StudioAPI.StudioLoaded || global::Studio.Studio.Instance == null)
                return false;

            var dic = global::Studio.Studio.Instance.dicObjectCtrl;
            if (dic == null) return false;

            int sig = dic.Count * 397;
            foreach (var kv in dic)
            {
                if (kv.Value is OCIChar || kv.Value is OCILight)
                    sig = unchecked(sig * 31 + kv.Key);
            }

            bool staleRef = false;
            for (int i = 0; i < Lights.Count; i++)
            {
                if (!StudioReflect.TryGetValidLight(Lights[i].ObjectKey, Lights[i].Light, out _))
                {
                    staleRef = true;
                    break;
                }
            }
            if (!staleRef)
            {
                for (int i = 0; i < Characters.Count; i++)
                {
                    if (!StudioReflect.IsValidCharacter(Characters[i].ObjectKey, Characters[i].Char))
                    {
                        staleRef = true;
                        break;
                    }
                }
            }

            if (sig != _lastObjectSignature || staleRef)
            {
                RefreshSceneObjects();
                _lastObjectSignature = sig;
                return true;
            }
            return false;
        }

        public void RefreshSceneObjects()
        {
            Characters.Clear();
            Lights.Clear();

            if (!StudioAPI.StudioLoaded || global::Studio.Studio.Instance == null)
                return;

            var dic = global::Studio.Studio.Instance.dicObjectCtrl;
            if (dic == null) return;

            int sig = dic.Count * 397;
            foreach (var kv in dic)
            {
                if (kv.Value is OCIChar c && StudioReflect.IsValidCharacter(kv.Key, c))
                {
                    sig = unchecked(sig * 31 + kv.Key);
                    string name = !string.IsNullOrEmpty(c.treeNodeObject.textName)
                        ? c.treeNodeObject.textName
                        : $"Character #{kv.Key}";
                    Characters.Add(new SceneCharacterEntry { ObjectKey = kv.Key, Name = name, Char = c });
                }
                else if (kv.Value is OCILight l && StudioReflect.TryGetValidLight(kv.Key, l, out _))
                {
                    sig = unchecked(sig * 31 + kv.Key);
                    string name = !string.IsNullOrEmpty(l.treeNodeObject.textName)
                        ? l.treeNodeObject.textName
                        : $"Light #{kv.Key}";
                    Lights.Add(new SceneLightEntry { ObjectKey = kv.Key, Name = name, Light = l });
                }
            }
            _lastObjectSignature = sig;
        }

        public void ScanAnimations()
        {
            Animations.Clear();
            AnimationGroups.Clear();
            AnimationGroups.Add("All Groups");

            if (!StudioAPI.StudioLoaded || Info.Instance == null) return;

            var info = Info.Instance;
            var table = info.dicAnimeLoadInfo;
            if (table == null) return;

            bool hasSideloader = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.bepis.bepinex.sideloader");
            var seenGroups = new HashSet<string>(StringComparer.Ordinal);

            foreach (var gkv in info.dicAGroupCategory.OrderBy(x => x.Value.sort))
            {
                if (!table.TryGetValue(gkv.Key, out var cats)) continue;
                string gName = string.IsNullOrEmpty(gkv.Value.name) ? $"Group {gkv.Key}" : gkv.Value.name;

                bool groupHasAny = false;
                foreach (var ckv in gkv.Value.dicCategory.OrderBy(x => x.Value.sort))
                {
                    if (!cats.TryGetValue(ckv.Key, out var anims) || anims == null) continue;
                    string cName = string.IsNullOrEmpty(ckv.Value.name) ? $"Category {ckv.Key}" : ckv.Value.name;

                    foreach (var akv in anims)
                    {
                        string key = $"b:{gkv.Key}:{ckv.Key}:{akv.Key}";
                        string source = "Base Game";

                        if (hasSideloader && akv.Key >= 10000 &&
                            TryResolveSideloaderMod(akv.Key, gkv.Key, ckv.Key, out string guid, out int slot, out string modName))
                        {
                            key = $"m:{guid}:{slot}:{gkv.Key}:{ckv.Key}";
                            source = modName;
                        }

                        Animations.Add(new AnimationEntry
                        {
                            StableKey = key,
                            GroupName = gName,
                            CategoryName = cName,
                            Name = string.IsNullOrEmpty(akv.Value?.name) ? $"#{akv.Key}" : akv.Value.name,
                            Source = source,
                            Group = gkv.Key,
                            Category = ckv.Key,
                            No = akv.Key,
                            LoadInfo = akv.Value
                        });
                        groupHasAny = true;
                    }
                }
                if (groupHasAny && seenGroups.Add(gName))
                    AnimationGroups.Add(gName);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryResolveSideloaderMod(int localSlot, int group, int category, out string guid, out int slot, out string name)
        {
            guid = null;
            slot = 0;
            name = null;
            try
            {
                var infos = Sideloader.AutoResolver.UniversalAutoResolver.GetStudioResolveInfos(localSlot, false);
                if (infos == null) return false;

                foreach (var r in infos)
                {
                    if (r == null) continue;
                    if (StudioReflect.GetMember<bool>(r, "ResolveItem", false)) continue;
                    int rLocal = StudioReflect.GetMember<int>(r, "LocalSlot", -1);
                    if (rLocal != localSlot) continue;
                    if (r.Group != group || r.Category != category) continue;

                    guid = r.GUID;
                    slot = r.Slot;
                    name = string.IsNullOrEmpty(r.Name) ? r.GUID : r.Name;
                    return true;
                }
            }
            catch { }
            return false;
        }

        public void ScanPoses()
        {
            Poses.Clear();
            PoseFolders.Clear();
            PoseFolders.Add("All Folders");

            string poseRoot = Path.Combine(Paths.GameRootPath, "UserData", "studio", "pose");
            if (!Directory.Exists(poseRoot)) return;

            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in Directory.EnumerateFiles(poseRoot, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(path);
                if (!ext.Equals(".dat", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (TryReadPoseHeader(path, out string poseName, out int sex))
                {
                    string relDir = Path.GetDirectoryName(path)?.Substring(poseRoot.Length).TrimStart(Path.DirectorySeparatorChar) ?? "";
                    string folder = string.IsNullOrEmpty(relDir) ? "Root" : relDir;
                    Poses.Add(new PoseEntry
                    {
                        Name = string.IsNullOrEmpty(poseName) ? Path.GetFileNameWithoutExtension(path) : poseName,
                        FilePath = path,
                        Folder = folder,
                        Sex = sex
                    });
                    folders.Add(folder);
                }
            }

            foreach (var f in folders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                PoseFolders.Add(f);
        }

        private static bool TryReadPoseHeader(string path, out string poseName, out int sex)
        {
            poseName = null;
            sex = -1;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
                {
                    long start = GetPngLength(fs);
                    if (start < 0) return false;

                    fs.Position = start;
                    int tagLen = Read7BitInt(fs);
                    if (tagLen != PoseTagBytes.Length) return false;

                    var tag = new byte[tagLen];
                    if (fs.Read(tag, 0, tagLen) != tagLen) return false;
                    for (int i = 0; i < tagLen; i++)
                        if (tag[i] != PoseTagBytes[i]) return false;

                    ReadInt32(fs);
                    sex = ReadInt32(fs);

                    int nameLen = Read7BitInt(fs);
                    if (nameLen < 0 || nameLen > 4096 || fs.Position + nameLen > fs.Length) return false;
                    var nb = new byte[nameLen];
                    if (fs.Read(nb, 0, nameLen) != nameLen) return false;
                    poseName = Encoding.UTF8.GetString(nb);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static long GetPngLength(Stream s)
        {
            long start = s.Position;
            var sig = new byte[8];
            if (s.Read(sig, 0, 8) != 8) { s.Position = start; return 0; }
            for (int i = 0; i < 8; i++)
                if (sig[i] != PngSignature[i]) { s.Position = start; return 0; }

            var head = new byte[8];
            while (true)
            {
                if (s.Read(head, 0, 8) != 8) return -1;
                int len = (head[0] << 24) | (head[1] << 16) | (head[2] << 8) | head[3];
                if (len < 0 || s.Position + len + 4 > s.Length) return -1;
                s.Position += len + 4;
                if (head[4] == 'I' && head[5] == 'E' && head[6] == 'N' && head[7] == 'D') break;
            }
            long end = s.Position - start;
            s.Position = start;
            return end;
        }

        private static int ReadInt32(Stream s)
        {
            var b = new byte[4];
            if (s.Read(b, 0, 4) != 4) throw new EndOfStreamException();
            return BitConverter.ToInt32(b, 0);
        }

        private static int Read7BitInt(Stream s)
        {
            int val = 0, shift = 0;
            for (int i = 0; i < 5; i++)
            {
                int b = s.ReadByte();
                if (b < 0) return -1;
                val |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) return val;
                shift += 7;
            }
            return -1;
        }
    }
}