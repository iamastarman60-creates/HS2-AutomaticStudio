using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Xml;
using AutomaticStudio.Controllers;
using AutomaticStudio.Data;
using HarmonyLib;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Core
{
    internal static class TimelineBridge
    {
        private const string OwnerId = "AutomaticStudio";
        private const string TrackId = "sequenceTime";
        private const string TrackDisplayName = "Sequence Time";

        private static Type _timelineType;
        private static bool _registered;
        private static float? _bakeValueOverride;

        public static bool IsAvailable => ResolveTimelineType() != null;
        public static bool HasBakedTrack { get; private set; }
        public static string LastBakedSignature { get; private set; } = string.Empty;
        public static float LastBakedDuration { get; private set; }

        private static Type ResolveTimelineType()
        {
            if (_timelineType == null)
                _timelineType = AccessTools.TypeByName("Timeline.Timeline");
            return _timelineType;
        }

        private static object GetTimelineInstance()
        {
            var t = ResolveTimelineType();
            if (t == null) return null;

            var selfField = AccessTools.Field(t, "_self") ?? AccessTools.Field(t, "instance") ?? AccessTools.Field(t, "_instance");
            if (selfField != null)
            {
                var val = selfField.GetValue(null);
                if (val != null) return val;
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(t))
                return UnityEngine.Object.FindObjectOfType(t);

            return null;
        }

        public static bool TryRegister()
        {
            if (_registered) return true;
            var tlType = ResolveTimelineType();
            if (tlType == null) return false;

            try
            {
                var addStatic = AccessTools.Method(tlType, "AddInterpolableModelStatic");
                if (addStatic == null)
                {
                    Plugin.Log?.LogWarning("TimelineBridge: AddInterpolableModelStatic not found.");
                    return false;
                }

                var ps = addStatic.GetParameters();
                if (ps.Length < 14)
                {
                    Plugin.Log?.LogWarning($"TimelineBridge: Unexpected AddInterpolableModelStatic parameter count ({ps.Length}).");
                    return false;
                }

                Type interpDelType = ps[4].ParameterType;
                var interpMethod = typeof(TimelineBridge).GetMethod(nameof(OnTimelineInterpolate), BindingFlags.NonPublic | BindingFlags.Static);
                Delegate onInterpolate = Delegate.CreateDelegate(interpDelType, interpMethod);

                Func<ObjectCtrlInfo, bool> isCompatible = _ => true;
                Func<ObjectCtrlInfo, object, object> getValue = (_, __) => _bakeValueOverride ?? (Plugin.Player != null ? Plugin.Player.CurrentTime : 0f);
                Func<object, XmlNode, object> readXml = (_, node) =>
                {
                    try
                    {
                        var attr = node?.Attributes?["value"];
                        return attr != null ? XmlConvert.ToSingle(attr.Value) : 0f;
                    }
                    catch { return 0f; }
                };
                Action<object, XmlTextWriter, object> writeXml = (_, writer, val) =>
                {
                    float f = val != null ? Convert.ToSingle(val, CultureInfo.InvariantCulture) : 0f;
                    writer.WriteAttributeString("value", XmlConvert.ToString(f));
                };
                Func<ObjectCtrlInfo, object, object, object, bool> checkIntegrity = (_, __, left, right) => left is float && right is float;

                object[] invokeArgs = new object[ps.Length];
                invokeArgs[0] = OwnerId;
                invokeArgs[1] = TrackId;
                invokeArgs[2] = null;
                invokeArgs[3] = TrackDisplayName;
                invokeArgs[4] = onInterpolate; // interpolateBefore (runs before LateUpdate blendshapes)
                invokeArgs[5] = null;          // interpolateAfter
                invokeArgs[6] = isCompatible;
                invokeArgs[7] = getValue;
                invokeArgs[8] = readXml;
                invokeArgs[9] = writeXml;
                invokeArgs[10] = null;         // readParameterFromXml
                invokeArgs[11] = null;         // writeParameterToXml
                invokeArgs[12] = checkIntegrity;
                invokeArgs[13] = false;        // useOciInHash = false (single global master track)
                if (ps.Length > 14) invokeArgs[14] = null; // getFinalName
                if (ps.Length > 15) invokeArgs[15] = null; // shouldShow

                addStatic.Invoke(null, invokeArgs);
                _registered = true;
                Plugin.Log?.LogInfo("TimelineBridge: Registered 'AutomaticStudio -> Sequence Time' master track with Timeline 1.5.6.");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("TimelineBridge.TryRegister failed: " + ex);
                return false;
            }
        }

        private static void OnTimelineInterpolate(ObjectCtrlInfo oci, object parameter, object leftValue, object rightValue, float factor)
        {
            if (Plugin.Player == null || leftValue == null || rightValue == null) return;
            try
            {
                float left = Convert.ToSingle(leftValue, CultureInfo.InvariantCulture);
                float right = Convert.ToSingle(rightValue, CultureInfo.InvariantCulture);
                float seqTime = Mathf.Lerp(left, right, factor);
                Plugin.Player.EvaluateExternalTime(seqTime);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug("TimelineBridge.OnTimelineInterpolate error: " + ex.Message);
            }
        }

        public static bool BakeToTimeline(SequenceProject project, SequencePlayer player, out string status)
        {
            if (!TryRegister())
            {
                status = "Timeline 1.5.6 plugin not found or could not register.";
                return false;
            }

            if (project == null || project.IsEmpty())
            {
                status = "Add actions to your sequence before baking to Timeline.";
                return false;
            }

            float seqDuration = player.RecalculateTotalDuration();
            if (seqDuration <= 0.05f)
            {
                status = "Sequence total duration must be greater than 0.0s to bake.";
                return false;
            }

            var tl = GetTimelineInstance();
            if (tl == null)
            {
                status = "Timeline instance is not active in Studio yet.";
                return false;
            }

            try
            {
                float speed = Mathf.Clamp(project.PlaybackSpeed, 0.1f, 5.0f);
                float timelineDuration = Mathf.Max(0.1f, seqDuration / speed);

                // Stop Automatic Studio's internal playback so Timeline takes clean control
                player.Stop();

                // Remove any previous Automatic Studio track so re-baking updates cleanly in-place
                var existing = FindOurInterpolable(tl);
                if (existing != null)
                {
                    var removeMi = AccessTools.Method(_timelineType, "RemoveInterpolable");
                    removeMi?.Invoke(tl, new[] { existing });
                }

                // Locate our registered InterpolableModel inside Timeline
                var model = FindOurModel(tl);
                if (model == null)
                {
                    status = "Could not locate registered AutomaticStudio model inside Timeline.";
                    return false;
                }

                // Add the single master track to Timeline
                var addInterpMi = AccessTools.Method(_timelineType, "AddInterpolable");
                if (addInterpMi == null)
                {
                    status = "Timeline.AddInterpolable method not found.";
                    return false;
                }
                addInterpMi.Invoke(tl, new[] { model });

                var interp = FindOurInterpolable(tl);
                if (interp == null)
                {
                    status = "Timeline created track, but could not retrieve interpolable handle.";
                    return false;
                }

                // Set Timeline duration to match sequence duration / speed
                SetTimelineDuration(tl, timelineDuration);

                // Add linear start (0.0s -> 0.0s) and end (timelineDur -> seqDur) keyframes
                var addKfMi = AccessTools.Method(_timelineType, "AddKeyframe");
                if (addKfMi == null)
                {
                    status = "Timeline.AddKeyframe method not found.";
                    return false;
                }

                _bakeValueOverride = 0f;
                addKfMi.Invoke(tl, new object[] { interp, 0f });

                _bakeValueOverride = seqDuration;
                addKfMi.Invoke(tl, new object[] { interp, timelineDuration });
                _bakeValueOverride = null;

                // Ensure constant-speed linear interpolation between start and end keyframes
                ForceLinearCurves(interp);

                // Refresh Timeline UI and seek playhead to 0.0s
                AccessTools.Method(_timelineType, "UpdateInterpolablesView")?.Invoke(tl, null);
                AccessTools.Method(_timelineType, "SeekPlaybackTime")?.Invoke(tl, new object[] { 0f });

                HasBakedTrack = true;
                LastBakedDuration = timelineDuration;
                LastBakedSignature = player.ComputeBakeSignature();

                status = $"Baked to Timeline 1.5.6: 1 track, 2 linear keyframes (0.0s → {timelineDuration.ToString("0.00", CultureInfo.InvariantCulture)}s). Ready for VideoExport!";
                return true;
            }
            catch (Exception ex)
            {
                _bakeValueOverride = null;
                Plugin.Log?.LogWarning("TimelineBridge.BakeToTimeline failed: " + ex);
                status = "Bake failed: " + ex.Message;
                return false;
            }
        }

        public static bool RemoveFromTimeline(out string status)
        {
            var tl = GetTimelineInstance();
            if (tl == null)
            {
                status = "Timeline not active.";
                return false;
            }

            try
            {
                var existing = FindOurInterpolable(tl);
                if (existing == null)
                {
                    HasBakedTrack = false;
                    LastBakedSignature = string.Empty;
                    status = "No Automatic Studio track found in Timeline.";
                    return false;
                }

                AccessTools.Method(_timelineType, "RemoveInterpolable")?.Invoke(tl, new[] { existing });
                AccessTools.Method(_timelineType, "UpdateInterpolablesView")?.Invoke(tl, null);
                HasBakedTrack = false;
                LastBakedSignature = string.Empty;
                status = "Removed Automatic Studio track from Timeline.";
                return true;
            }
            catch (Exception ex)
            {
                status = "Remove track failed: " + ex.Message;
                return false;
            }
        }

        public static bool ToggleTimelineWindow(out string status)
        {
            var tl = GetTimelineInstance();
            if (tl == null)
            {
                status = "Timeline 1.5.6 is not active.";
                return false;
            }

            try
            {
                var mi = AccessTools.Method(_timelineType, "ToggleUiVisible");
                if (mi != null)
                {
                    mi.Invoke(tl, null);
                    status = "Toggled Timeline 1.5.6 window.";
                    return true;
                }
                status = "Timeline.ToggleUiVisible not found.";
                return false;
            }
            catch (Exception ex)
            {
                status = "Could not toggle Timeline window: " + ex.Message;
                return false;
            }
        }

        public static void StopTimeline()
        {
            var tl = GetTimelineInstance();
            if (tl == null) return;
            try
            {
                AccessTools.Method(_timelineType, "Stop")?.Invoke(tl, null);
            }
            catch { }
        }

        private static object FindOurInterpolable(object tl)
        {
            var getAll = AccessTools.Method(_timelineType, "GetAllInterpolables");
            if (getAll == null) return null;

            var all = getAll.Invoke(tl, new object[] { false }) as IEnumerable;
            if (all == null) return null;

            foreach (var item in all)
            {
                if (item == null) continue;
                string owner = StudioReflect.GetMember<string>(item, "owner", null);
                string id = StudioReflect.GetMember<string>(item, "id", null);
                if (string.Equals(owner, OwnerId, StringComparison.Ordinal) &&
                    string.Equals(id, TrackId, StringComparison.Ordinal))
                    return item;
            }
            return null;
        }

        private static object FindOurModel(object tl)
        {
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            foreach (var fi in _timelineType.GetFields(flags))
            {
                object container = null;
                try { container = fi.IsStatic ? fi.GetValue(null) : fi.GetValue(tl); }
                catch { continue; }

                var found = SearchModelContainer(container);
                if (found != null) return found;
            }
            return null;
        }

        private static object SearchModelContainer(object container)
        {
            if (container == null || container is string) return null;

            if (container is IDictionary dict)
            {
                foreach (DictionaryEntry entry in dict)
                {
                    if (IsOurModel(entry.Value)) return entry.Value;
                    if (entry.Value is IEnumerable sub && !(entry.Value is string))
                    {
                        foreach (var item in sub)
                            if (IsOurModel(item)) return item;
                    }
                }
                return null;
            }

            if (container is IEnumerable seq)
            {
                foreach (var item in seq)
                    if (IsOurModel(item)) return item;
            }

            return null;
        }

        private static bool IsOurModel(object obj)
        {
            if (obj == null) return false;
            var tName = obj.GetType().Name;
            if (tName != "InterpolableModel") return false;
            string owner = StudioReflect.GetMember<string>(obj, "owner", null);
            string id = StudioReflect.GetMember<string>(obj, "id", null);
            return string.Equals(owner, OwnerId, StringComparison.Ordinal) &&
                   string.Equals(id, TrackId, StringComparison.Ordinal);
        }

        private static void SetTimelineDuration(object tl, float seconds)
        {
            int mins = Mathf.FloorToInt(seconds / 60f);
            float remSec = seconds - mins * 60f;
            string mmss = $"{mins:00}:{remSec.ToString("00.00", CultureInfo.InvariantCulture)}";

            var updateDur = AccessTools.Method(_timelineType, "UpdateDuration");
            var getDur = AccessTools.Method(_timelineType, "get_duration");

            if (updateDur != null)
            {
                updateDur.Invoke(tl, new object[] { mmss });
                if (getDur != null)
                {
                    float cur = Convert.ToSingle(getDur.Invoke(tl, null), CultureInfo.InvariantCulture);
                    if (Mathf.Abs(cur - seconds) <= 0.15f) return;
                }

                // Fallback to raw seconds string if MM:SS.ff wasn't accepted
                updateDur.Invoke(tl, new object[] { seconds.ToString("0.00", CultureInfo.InvariantCulture) });
                if (getDur != null)
                {
                    float cur = Convert.ToSingle(getDur.Invoke(tl, null), CultureInfo.InvariantCulture);
                    if (Mathf.Abs(cur - seconds) <= 0.15f) return;
                }
            }

            // Final fallback: direct backing field
            StudioReflect.SetMember(tl, "_duration", seconds);
        }

        private static void ForceLinearCurves(object interp)
        {
            try
            {
                var kfs = StudioReflect.GetMember<object>(interp, "keyframes", null) as IDictionary;
                if (kfs == null) return;

                foreach (DictionaryEntry entry in kfs)
                {
                    if (entry.Value == null) continue;
                    StudioReflect.SetMember(entry.Value, "curve", AnimationCurve.Linear(0f, 0f, 1f, 1f));
                }
            }
            catch { }
        }
    }
}