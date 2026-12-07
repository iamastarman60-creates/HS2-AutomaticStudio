using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AutomaticStudio.Controllers;
using AutomaticStudio.Core;
using AutomaticStudio.Scanners;
using BepInEx;
using UnityEngine;

namespace AutomaticStudio.Data
{
    internal static class SequenceStorage
    {
        public static string SequencesDir => Path.Combine(Paths.GameRootPath, "UserData", "AutomaticStudio", "Sequences");

        public static List<string> ListPresetFiles()
        {
            try
            {
                if (!Directory.Exists(SequencesDir)) return new List<string>();
                return Directory.EnumerateFiles(SequencesDir, "*.json", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        public static bool SavePresetFile(SequenceProject project, out string savedPath, out string status)
        {
            savedPath = null;
            try
            {
                Directory.CreateDirectory(SequencesDir);
                string fileName = SanitizeFileName(string.IsNullOrWhiteSpace(project.Name) ? "Untitled_Sequence" : project.Name.Trim());
                if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    fileName += ".json";

                savedPath = Path.Combine(SequencesDir, fileName);
                string json = ToJson(project);
                File.WriteAllText(savedPath, json, new UTF8Encoding(false));
                status = $"Saved preset: {fileName}";
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("SavePresetFile failed: " + ex);
                status = "Save failed: " + ex.Message;
                return false;
            }
        }

        public static SequenceProject LoadPresetFile(string path, out string status)
        {
            try
            {
                if (!File.Exists(path))
                {
                    status = "Preset file not found.";
                    return null;
                }
                string json = File.ReadAllText(path, Encoding.UTF8);
                var proj = FromJson(json);
                if (proj == null)
                {
                    status = "Invalid sequence JSON file.";
                    return null;
                }
                status = $"Loaded preset: {Path.GetFileName(path)}";
                return proj;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("LoadPresetFile failed: " + ex);
                status = "Load failed: " + ex.Message;
                return null;
            }
        }

        public static bool DeletePresetFile(string path, out string status)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                status = $"Deleted preset: {Path.GetFileName(path)}";
                return true;
            }
            catch (Exception ex)
            {
                status = "Delete failed: " + ex.Message;
                return false;
            }
        }

        public static SequenceAction CloneAction(SequenceAction src)
        {
            return new SequenceAction
            {
                Id = Guid.NewGuid().ToString("N"),
                Type = src.Type,
                DisplayName = src.DisplayName,
                DurationMode = src.DurationMode,
                DurationSeconds = src.DurationSeconds,
                AnimationKey = src.AnimationKey,
                AnimGroup = src.AnimGroup,
                AnimCategory = src.AnimCategory,
                AnimNo = src.AnimNo,
                AnimSpeed = src.AnimSpeed,
                AnimPattern = src.AnimPattern,
                AnimForceLoop = src.AnimForceLoop,
                PoseFilePath = src.PoseFilePath,
                EyebrowPattern = src.EyebrowPattern,
                EyesPattern = src.EyesPattern,
                MouthPattern = src.MouthPattern,
                EyebrowOpenMax = src.EyebrowOpenMax,
                EyesOpenMax = src.EyesOpenMax,
                MouthOpenMax = src.MouthOpenMax,
                BlinkEnabled = src.BlinkEnabled,
                BlendshapeOverrides = src.BlendshapeOverrides != null
                    ? new Dictionary<string, float>(src.BlendshapeOverrides, StringComparer.Ordinal)
                    : new Dictionary<string, float>(StringComparer.Ordinal),
                LeftHandPattern = src.LeftHandPattern,
                RightHandPattern = src.RightHandPattern,
                LightPresetName = src.LightPresetName,
                TargetLightObjectKey = src.TargetLightObjectKey,
                LightKindNo = src.LightKindNo,
                LightEnabled = src.LightEnabled,
                LightIntensity = src.LightIntensity,
                LightRange = src.LightRange,
                LightSpotAngle = src.LightSpotAngle,
                LightPosition = src.LightPosition != null ? (float[])src.LightPosition.Clone() : null,
                LightRotation = src.LightRotation != null ? (float[])src.LightRotation.Clone() : null,
                LightColorRgba = src.LightColorRgba != null ? (float[])src.LightColorRgba.Clone() : null,
                EnvironmentPresetName = src.EnvironmentPresetName,
                AmbientColorRgba = src.AmbientColorRgba != null ? (float[])src.AmbientColorRgba.Clone() : null,
                AmbientIntensity = src.AmbientIntensity,
                EnableFog = src.EnableFog,
                FogColorRgba = src.FogColorRgba != null ? (float[])src.FogColorRgba.Clone() : null,
                FogDensity = src.FogDensity,
                ShadowDistance = src.ShadowDistance
            };
        }

        /// <summary>
        /// Folds a project's PlaybackSpeed directly into each action's AnimSpeed and DurationSeconds,
        /// then resets project.PlaybackSpeed to 1.0x so chained sequences each keep their own speed.
        /// </summary>
        public static float BakeSpeedIntoActions(SequenceProject project)
        {
            if (project == null) return 1.0f;
            float speed = Mathf.Clamp(project.PlaybackSpeed, 0.1f, 5.0f);
            if (Mathf.Abs(speed - 1.0f) <= 0.005f)
            {
                project.PlaybackSpeed = 1.0f;
                return 1.0f;
            }

            BakeLaneSpeed(project.LightingLane, speed);
            BakeLaneSpeed(project.EnvironmentLane, speed);
            if (project.CharacterLanes != null)
            {
                for (int i = 0; i < project.CharacterLanes.Count; i++)
                    BakeLaneSpeed(project.CharacterLanes[i], speed);
            }

            project.PlaybackSpeed = 1.0f;
            return speed;
        }

        private static void BakeLaneSpeed(ActionLane lane, float speed)
        {
            if (lane?.Actions == null) return;
            for (int i = 0; i < lane.Actions.Count; i++)
            {
                var a = lane.Actions[i];
                if (a.Type == ActionType.Animation)
                {
                    a.AnimSpeed = Mathf.Clamp(a.AnimSpeed * speed, 0.1f, 10.0f);
                    if (a.DurationMode == DurationMode.CustomDuration || a.DurationMode == DurationMode.HoldUntilNext)
                        a.DurationSeconds = Mathf.Max(0.1f, Mathf.Round((a.DurationSeconds / speed) * 100f) / 100f);
                }
                else if (a.DurationMode != DurationMode.InstantApply)
                {
                    a.DurationSeconds = Mathf.Max(0.05f, Mathf.Round((a.DurationSeconds / speed) * 100f) / 100f);
                }
            }
        }

        /// <summary>
        /// Appends incoming sequence actions onto the end of target sequence.
        /// Preserves each sequence's own PlaybackSpeed by baking speeds into actions first,
        /// and inserts automatic Wait spacers on lanes that finished earlier than baseEnd.
        /// </summary>
        public static string AppendProject(
            SequenceProject target,
            SequenceProject incoming,
            SequencePlayer player,
            StudioScanner scanner,
            LightingController lighting)
        {
            if (target == null || incoming == null || player == null)
                return "Nothing to append.";

            float targetSpeed = BakeSpeedIntoActions(target);
            float incomingSpeed = BakeSpeedIntoActions(incoming);

            float baseEnd = player.RecalculateTotalDuration();
            int spawnedLights = AutoBindToScene(incoming, scanner, lighting, spawnMissingLights: true);
            int addedActions = 0;
            int waitSpacers = 0;
            string inName = string.IsNullOrWhiteSpace(incoming.Name) ? "Appended" : incoming.Name;

            if (incoming.LightingLane != null && incoming.LightingLane.Actions.Count > 0)
            {
                waitSpacers += AppendLaneWithSync(target.LightingLane, incoming.LightingLane, baseEnd, inName, player, out int added);
                addedActions += added;
            }

            if (incoming.EnvironmentLane != null && incoming.EnvironmentLane.Actions.Count > 0)
            {
                waitSpacers += AppendLaneWithSync(target.EnvironmentLane, incoming.EnvironmentLane, baseEnd, inName, player, out int added);
                addedActions += added;
            }

            if (incoming.CharacterLanes != null)
            {
                foreach (var inLane in incoming.CharacterLanes)
                {
                    if (inLane == null || inLane.Actions.Count == 0) continue;

                    var targetLane = target.CharacterLanes.FirstOrDefault(l => l.TargetObjectKey == inLane.TargetObjectKey);
                    if (targetLane == null)
                    {
                        targetLane = new ActionLane
                        {
                            Name = inLane.Name,
                            TargetObjectKey = inLane.TargetObjectKey,
                            IsGlobal = false
                        };
                        target.CharacterLanes.Add(targetLane);
                    }

                    waitSpacers += AppendLaneWithSync(targetLane, inLane, baseEnd, inName, player, out int added);
                    addedActions += added;
                }
            }

            float newTotal = player.RecalculateTotalDuration();
            var parts = new List<string>
            {
                $"+{addedActions} actions",
                $"speeds {targetSpeed.ToString("0.##", CultureInfo.InvariantCulture)}x + {incomingSpeed.ToString("0.##", CultureInfo.InvariantCulture)}x",
                $"total {newTotal.ToString("0.0", CultureInfo.InvariantCulture)}s"
            };
            if (waitSpacers > 0) parts.Add($"{waitSpacers} sync wait(s)");
            if (spawnedLights > 0) parts.Add($"spawned {spawnedLights} light(s)");
            return string.Join(", ", parts);
        }

        private static int AppendLaneWithSync(
            ActionLane targetLane,
            ActionLane incomingLane,
            float baseEnd,
            string incomingName,
            SequencePlayer player,
            out int addedCount)
        {
            addedCount = 0;
            int waitsAdded = 0;

            float curEnd = player.GetLaneDuration(targetLane);
            float gap = baseEnd - curEnd;

            if (gap > 0.05f)
            {
                targetLane.Actions.Add(new SequenceAction
                {
                    Type = ActionType.Wait,
                    DisplayName = $"Wait (Sync → {incomingName})",
                    DurationMode = DurationMode.CustomDuration,
                    DurationSeconds = Mathf.Round(gap * 100f) / 100f
                });
                waitsAdded = 1;
            }

            for (int i = 0; i < incomingLane.Actions.Count; i++)
            {
                targetLane.Actions.Add(CloneAction(incomingLane.Actions[i]));
                addedCount++;
            }

            return waitsAdded;
        }

        public static int AutoBindToScene(
            SequenceProject project,
            StudioScanner scanner,
            LightingController lighting,
            bool spawnMissingLights = true)
        {
            if (project == null || scanner == null) return 0;

            var usedCharKeys = new HashSet<int>();
            for (int i = 0; i < project.CharacterLanes.Count; i++)
            {
                var lane = project.CharacterLanes[i];
                var byKey = scanner.Characters.FirstOrDefault(c => c.ObjectKey == lane.TargetObjectKey);
                if (byKey != null)
                {
                    usedCharKeys.Add(byKey.ObjectKey);
                    lane.Name = byKey.Name;
                    continue;
                }

                var byName = scanner.Characters.FirstOrDefault(c =>
                    !usedCharKeys.Contains(c.ObjectKey) &&
                    string.Equals(c.Name, lane.Name, StringComparison.OrdinalIgnoreCase));
                if (byName != null)
                {
                    lane.TargetObjectKey = byName.ObjectKey;
                    lane.Name = byName.Name;
                    usedCharKeys.Add(byName.ObjectKey);
                    continue;
                }

                var fallback = scanner.Characters.FirstOrDefault(c => !usedCharKeys.Contains(c.ObjectKey))
                    ?? scanner.Characters.FirstOrDefault();
                if (fallback != null)
                {
                    lane.TargetObjectKey = fallback.ObjectKey;
                    lane.Name = fallback.Name;
                    usedCharKeys.Add(fallback.ObjectKey);
                }
            }

            int spawnedCount = 0;
            if (project.LightingLane != null && project.LightingLane.Actions.Count > 0)
            {
                var usedLightKeys = new HashSet<int>();
                var remappedKeys = new Dictionary<int, int>();

                foreach (var act in project.LightingLane.Actions)
                {
                    if (act.Type != ActionType.Light) continue;
                    int oldKey = act.TargetLightObjectKey;
                    if (remappedKeys.ContainsKey(oldKey)) continue;

                    var exact = scanner.Lights.FirstOrDefault(l =>
                        l.ObjectKey == oldKey &&
                        !usedLightKeys.Contains(l.ObjectKey) &&
                        StudioReflect.TryGetValidLight(l.ObjectKey, l.Light, out _));
                    if (exact != null)
                    {
                        remappedKeys[oldKey] = exact.ObjectKey;
                        usedLightKeys.Add(exact.ObjectKey);
                    }
                }

                foreach (var act in project.LightingLane.Actions)
                {
                    if (act.Type != ActionType.Light) continue;
                    int oldKey = act.TargetLightObjectKey;
                    if (remappedKeys.ContainsKey(oldKey)) continue;

                    int desiredKind = act.LightKindNo >= 0 && act.LightKindNo <= 2 ? act.LightKindNo : 2;

                    var byKind = scanner.Lights.FirstOrDefault(l =>
                    {
                        if (usedLightKeys.Contains(l.ObjectKey)) return false;
                        if (!StudioReflect.TryGetValidLight(l.ObjectKey, l.Light, out var unityLight)) return false;
                        int k = unityLight.type == LightType.Directional ? 0 : unityLight.type == LightType.Point ? 1 : 2;
                        return k == desiredKind;
                    });

                    if (byKind != null)
                    {
                        remappedKeys[oldKey] = byKind.ObjectKey;
                        usedLightKeys.Add(byKind.ObjectKey);
                        continue;
                    }

                    if (spawnMissingLights && lighting != null)
                    {
                        var spawned = lighting.SpawnLight(desiredKind);
                        if (spawned != null)
                        {
                            scanner.RefreshSceneObjects();
                            var entry = scanner.Lights.FirstOrDefault(l => ReferenceEquals(l.Light, spawned));
                            if (entry != null)
                            {
                                var baseSnap = lighting.CaptureLight(entry.Light);
                                var targetSnap = lighting.ActionToLightSnapshot(act, baseSnap);
                                var initialSnap = targetSnap;
                                initialSnap.Intensity = 0f;
                                lighting.ApplyLightSnapshot(entry.ObjectKey, entry.Light, initialSnap);

                                remappedKeys[oldKey] = entry.ObjectKey;
                                usedLightKeys.Add(entry.ObjectKey);
                                spawnedCount++;
                            }
                        }
                    }
                }

                foreach (var act in project.LightingLane.Actions)
                {
                    if (act.Type != ActionType.Light) continue;
                    if (remappedKeys.TryGetValue(act.TargetLightObjectKey, out int newKey))
                        act.TargetLightObjectKey = newKey;
                }
            }

            return spawnedCount;
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            }
            return sb.ToString();
        }

        // ===================================================================== SERIALIZATION (InvariantCulture)

        public static string ToJson(SequenceProject project)
        {
            var root = new Dictionary<string, object>
            {
                ["SchemaVersion"] = project.SchemaVersion,
                ["Name"] = project.Name ?? "Untitled Sequence",
                ["PlaybackSpeed"] = project.PlaybackSpeed,
                ["Loop"] = project.Loop,
                ["LightingLane"] = LaneToMap(project.LightingLane),
                ["EnvironmentLane"] = LaneToMap(project.EnvironmentLane),
                ["CharacterLanes"] = project.CharacterLanes.Select(LaneToMap).Cast<object>().ToList()
            };
            var sb = new StringBuilder(2048);
            WriteJsonValue(sb, root, 0);
            return sb.ToString();
        }

        public static SequenceProject FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var parser = new JsonParser(json);
            if (!(parser.ParseValue() is Dictionary<string, object> root)) return null;

            var proj = new SequenceProject
            {
                SchemaVersion = ReadInt(root, "SchemaVersion", 1),
                Name = ReadString(root, "Name", "Untitled Sequence"),
                PlaybackSpeed = Mathf.Clamp(ReadFloat(root, "PlaybackSpeed", 1.0f), 0.1f, 5.0f),
                Loop = ReadBool(root, "Loop", true)
            };

            if (root.TryGetValue("LightingLane", out var llObj) && llObj is Dictionary<string, object> llMap)
                proj.LightingLane = MapToLane(llMap, true, "Scene Lighting");
            if (root.TryGetValue("EnvironmentLane", out var elObj) && elObj is Dictionary<string, object> elMap)
                proj.EnvironmentLane = MapToLane(elMap, true, "Scene Environment");

            if (root.TryGetValue("CharacterLanes", out var clsObj) && clsObj is List<object> clsList)
            {
                foreach (var item in clsList)
                {
                    if (item is Dictionary<string, object> laneMap)
                        proj.CharacterLanes.Add(MapToLane(laneMap, false, "Character"));
                }
            }

            return proj;
        }

        private static Dictionary<string, object> LaneToMap(ActionLane lane)
        {
            if (lane == null) lane = new ActionLane();
            return new Dictionary<string, object>
            {
                ["LaneId"] = lane.LaneId ?? Guid.NewGuid().ToString("N"),
                ["Name"] = lane.Name ?? "Lane",
                ["IsGlobal"] = lane.IsGlobal,
                ["TargetObjectKey"] = lane.TargetObjectKey,
                ["Actions"] = lane.Actions.Select(ActionToMap).Cast<object>().ToList()
            };
        }

        private static ActionLane MapToLane(Dictionary<string, object> map, bool defaultGlobal, string defaultName)
        {
            var lane = new ActionLane
            {
                LaneId = ReadString(map, "LaneId", Guid.NewGuid().ToString("N")),
                Name = ReadString(map, "Name", defaultName),
                IsGlobal = ReadBool(map, "IsGlobal", defaultGlobal),
                TargetObjectKey = ReadInt(map, "TargetObjectKey", -1)
            };

            if (map.TryGetValue("Actions", out var actsObj) && actsObj is List<object> acts)
            {
                foreach (var item in acts)
                {
                    if (item is Dictionary<string, object> actMap)
                        lane.Actions.Add(MapToAction(actMap));
                }
            }
            return lane;
        }

        private static Dictionary<string, object> ActionToMap(SequenceAction a)
        {
            var m = new Dictionary<string, object>
            {
                ["Id"] = a.Id ?? Guid.NewGuid().ToString("N"),
                ["Type"] = a.Type.ToString(),
                ["DisplayName"] = a.DisplayName ?? "",
                ["DurationMode"] = a.DurationMode.ToString(),
                ["DurationSeconds"] = a.DurationSeconds
            };

            switch (a.Type)
            {
                case ActionType.Animation:
                    m["AnimationKey"] = a.AnimationKey ?? "";
                    m["AnimGroup"] = a.AnimGroup;
                    m["AnimCategory"] = a.AnimCategory;
                    m["AnimNo"] = a.AnimNo;
                    m["AnimSpeed"] = a.AnimSpeed;
                    m["AnimPattern"] = a.AnimPattern;
                    m["AnimForceLoop"] = a.AnimForceLoop;
                    break;

                case ActionType.Pose:
                    m["PoseFilePath"] = a.PoseFilePath ?? "";
                    break;

                case ActionType.Expression:
                    m["EyebrowPattern"] = a.EyebrowPattern;
                    m["EyesPattern"] = a.EyesPattern;
                    m["MouthPattern"] = a.MouthPattern;
                    m["EyebrowOpenMax"] = a.EyebrowOpenMax;
                    m["EyesOpenMax"] = a.EyesOpenMax;
                    m["MouthOpenMax"] = a.MouthOpenMax;
                    m["BlinkEnabled"] = a.BlinkEnabled;
                    var bs = new Dictionary<string, object>();
                    if (a.BlendshapeOverrides != null)
                        foreach (var kv in a.BlendshapeOverrides) bs[kv.Key] = kv.Value;
                    m["BlendshapeOverrides"] = bs;
                    break;

                case ActionType.Gesture:
                    m["LeftHandPattern"] = a.LeftHandPattern;
                    m["RightHandPattern"] = a.RightHandPattern;
                    break;

                case ActionType.Light:
                    m["LightPresetName"] = a.LightPresetName ?? "";
                    m["TargetLightObjectKey"] = a.TargetLightObjectKey;
                    m["LightKindNo"] = a.LightKindNo;
                    m["LightEnabled"] = a.LightEnabled;
                    m["LightIntensity"] = a.LightIntensity;
                    m["LightRange"] = a.LightRange;
                    m["LightSpotAngle"] = a.LightSpotAngle;
                    if (a.LightPosition != null) m["LightPosition"] = FloatArrayToList(a.LightPosition);
                    if (a.LightRotation != null) m["LightRotation"] = FloatArrayToList(a.LightRotation);
                    if (a.LightColorRgba != null) m["LightColorRgba"] = FloatArrayToList(a.LightColorRgba);
                    break;

                case ActionType.Environment:
                    m["EnvironmentPresetName"] = a.EnvironmentPresetName ?? "";
                    if (a.AmbientColorRgba != null) m["AmbientColorRgba"] = FloatArrayToList(a.AmbientColorRgba);
                    m["AmbientIntensity"] = a.AmbientIntensity;
                    m["EnableFog"] = a.EnableFog;
                    if (a.FogColorRgba != null) m["FogColorRgba"] = FloatArrayToList(a.FogColorRgba);
                    m["FogDensity"] = a.FogDensity;
                    m["ShadowDistance"] = a.ShadowDistance;
                    break;

                case ActionType.Wait:
                    break;
            }

            return m;
        }

        private static SequenceAction MapToAction(Dictionary<string, object> m)
        {
            var act = new SequenceAction
            {
                Id = ReadString(m, "Id", Guid.NewGuid().ToString("N")),
                Type = ReadEnum(m, "Type", ActionType.Animation),
                DisplayName = ReadString(m, "DisplayName", ""),
                DurationMode = ReadEnum(m, "DurationMode", DurationMode.CustomDuration),
                DurationSeconds = ReadFloat(m, "DurationSeconds", 3.0f),

                AnimationKey = ReadString(m, "AnimationKey", null),
                AnimGroup = ReadInt(m, "AnimGroup", 0),
                AnimCategory = ReadInt(m, "AnimCategory", 0),
                AnimNo = ReadInt(m, "AnimNo", 0),
                AnimSpeed = ReadFloat(m, "AnimSpeed", 1.0f),
                AnimPattern = ReadFloat(m, "AnimPattern", 0.5f),
                AnimForceLoop = ReadBool(m, "AnimForceLoop", false),

                PoseFilePath = ReadString(m, "PoseFilePath", null),

                EyebrowPattern = ReadInt(m, "EyebrowPattern", -1),
                EyesPattern = ReadInt(m, "EyesPattern", -1),
                MouthPattern = ReadInt(m, "MouthPattern", -1),
                EyebrowOpenMax = ReadFloat(m, "EyebrowOpenMax", 1.0f),
                EyesOpenMax = ReadFloat(m, "EyesOpenMax", 1.0f),
                MouthOpenMax = ReadFloat(m, "MouthOpenMax", 0.0f),
                BlinkEnabled = ReadBool(m, "BlinkEnabled", true),

                LeftHandPattern = ReadInt(m, "LeftHandPattern", -1),
                RightHandPattern = ReadInt(m, "RightHandPattern", -1),

                LightPresetName = ReadString(m, "LightPresetName", null),
                TargetLightObjectKey = ReadInt(m, "TargetLightObjectKey", -1),
                LightKindNo = ReadInt(m, "LightKindNo", -1),
                LightEnabled = ReadBool(m, "LightEnabled", true),
                LightIntensity = ReadFloat(m, "LightIntensity", 1.0f),
                LightRange = ReadFloat(m, "LightRange", 10.0f),
                LightSpotAngle = ReadFloat(m, "LightSpotAngle", 45.0f),
                LightPosition = ReadFloatArray(m, "LightPosition"),
                LightRotation = ReadFloatArray(m, "LightRotation"),
                LightColorRgba = ReadFloatArray(m, "LightColorRgba"),

                EnvironmentPresetName = ReadString(m, "EnvironmentPresetName", null),
                AmbientColorRgba = ReadFloatArray(m, "AmbientColorRgba"),
                AmbientIntensity = ReadFloat(m, "AmbientIntensity", 1.0f),
                EnableFog = ReadBool(m, "EnableFog", false),
                FogColorRgba = ReadFloatArray(m, "FogColorRgba"),
                FogDensity = ReadFloat(m, "FogDensity", 0.01f),
                ShadowDistance = ReadFloat(m, "ShadowDistance", 120.0f)
            };

            if (m.TryGetValue("BlendshapeOverrides", out var bsObj) && bsObj is Dictionary<string, object> bsMap)
            {
                foreach (var kv in bsMap)
                    act.BlendshapeOverrides[kv.Key] = ToFloat(kv.Value, 0f);
            }

            return act;
        }

        // ===================================================================== JSON WRITER & PARSER

        private static List<object> FloatArrayToList(float[] arr)
        {
            var list = new List<object>(arr.Length);
            for (int i = 0; i < arr.Length; i++) list.Add(arr[i]);
            return list;
        }

        private static void WriteJsonValue(StringBuilder sb, object val, int indent)
        {
            if (val == null) { sb.Append("null"); return; }
            if (val is string s) { WriteJsonString(sb, s); return; }
            if (val is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (val is int iv) { sb.Append(iv.ToString(CultureInfo.InvariantCulture)); return; }
            if (val is float fv) { sb.Append(fv.ToString("0.####", CultureInfo.InvariantCulture)); return; }
            if (val is double dv) { sb.Append(dv.ToString("0.####", CultureInfo.InvariantCulture)); return; }

            if (val is Dictionary<string, object> dict)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (var kv in dict)
                {
                    AppendIndent(sb, indent + 2);
                    WriteJsonString(sb, kv.Key);
                    sb.Append(": ");
                    WriteJsonValue(sb, kv.Value, indent + 2);
                    if (++i < dict.Count) sb.Append(',');
                    sb.Append('\n');
                }
                AppendIndent(sb, indent);
                sb.Append('}');
                return;
            }

            if (val is List<object> list)
            {
                if (list.Count == 0) { sb.Append("[]"); return; }
                bool compact = list.All(x => x is float || x is double || x is int);
                if (compact)
                {
                    sb.Append('[');
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        WriteJsonValue(sb, list[i], indent);
                    }
                    sb.Append(']');
                }
                else
                {
                    sb.Append("[\n");
                    for (int i = 0; i < list.Count; i++)
                    {
                        AppendIndent(sb, indent + 2);
                        WriteJsonValue(sb, list[i], indent + 2);
                        if (i + 1 < list.Count) sb.Append(',');
                        sb.Append('\n');
                    }
                    AppendIndent(sb, indent);
                    sb.Append(']');
                }
            }
        }

        private static void AppendIndent(StringBuilder sb, int count)
        {
            for (int i = 0; i < count; i++) sb.Append(' ');
        }

        private static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class JsonParser
        {
            private readonly string _s;
            private int _i;

            public JsonParser(string s) { _s = s; }

            public object ParseValue()
            {
                SkipWs();
                if (_i >= _s.Length) return null;
                char c = _s[_i];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't') { _i += 4; return true; }
                if (c == 'f') { _i += 5; return false; }
                if (c == 'n') { _i += 4; return null; }
                return ParseNumber();
            }

            private Dictionary<string, object> ParseObject()
            {
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                _i++;
                SkipWs();
                if (_i < _s.Length && _s[_i] == '}') { _i++; return dict; }
                while (_i < _s.Length)
                {
                    SkipWs();
                    string key = ParseString();
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ':') _i++;
                    dict[key] = ParseValue();
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == '}') { _i++; break; }
                    break;
                }
                return dict;
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                _i++;
                SkipWs();
                if (_i < _s.Length && _s[_i] == ']') { _i++; return list; }
                while (_i < _s.Length)
                {
                    list.Add(ParseValue());
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == ']') { _i++; break; }
                    break;
                }
                return list;
            }

            private string ParseString()
            {
                if (_i >= _s.Length || _s[_i] != '"') return string.Empty;
                _i++;
                var sb = new StringBuilder();
                while (_i < _s.Length)
                {
                    char c = _s[_i++];
                    if (c == '"') break;
                    if (c == '\\' && _i < _s.Length)
                    {
                        char esc = _s[_i++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_i + 4 <= _s.Length && int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                {
                                    sb.Append((char)code);
                                    _i += 4;
                                }
                                break;
                        }
                    }
                    else sb.Append(c);
                }
                return sb.ToString();
            }

            private double ParseNumber()
            {
                int start = _i;
                while (_i < _s.Length && "0123456789+-eE.".IndexOf(_s[_i]) >= 0) _i++;
                string token = _s.Substring(start, _i - start);
                return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
            }

            private void SkipWs()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }
        }

        private static string ReadString(Dictionary<string, object> m, string k, string fb) =>
            m.TryGetValue(k, out var v) && v is string s ? s : fb;

        private static bool ReadBool(Dictionary<string, object> m, string k, bool fb) =>
            m.TryGetValue(k, out var v) && v is bool b ? b : fb;

        private static int ReadInt(Dictionary<string, object> m, string k, int fb)
        {
            if (!m.TryGetValue(k, out var v) || v == null) return fb;
            if (v is int i) return i;
            if (v is double d) return (int)Math.Round(d);
            return int.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : fb;
        }

        private static float ReadFloat(Dictionary<string, object> m, string k, float fb) =>
            m.TryGetValue(k, out var v) ? ToFloat(v, fb) : fb;

        private static float ToFloat(object v, float fb)
        {
            if (v == null) return fb;
            if (v is float f) return f;
            if (v is double d) return (float)d;
            if (v is int i) return i;
            return float.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : fb;
        }

        private static TEnum ReadEnum<TEnum>(Dictionary<string, object> m, string k, TEnum fb) where TEnum : struct
        {
            if (!m.TryGetValue(k, out var v) || v == null) return fb;
            if (v is string s && Enum.TryParse(s, true, out TEnum parsed)) return parsed;
            if (v is double d) return (TEnum)Enum.ToObject(typeof(TEnum), (int)d);
            return fb;
        }

        private static float[] ReadFloatArray(Dictionary<string, object> m, string k)
        {
            if (!m.TryGetValue(k, out var v) || !(v is List<object> list) || list.Count == 0) return null;
            var arr = new float[list.Count];
            for (int i = 0; i < list.Count; i++) arr[i] = ToFloat(list[i], 0f);
            return arr;
        }
    }
}