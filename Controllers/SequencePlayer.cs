using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AutomaticStudio.Core;
using AutomaticStudio.Data;
using AutomaticStudio.Scanners;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Controllers
{
    internal sealed class ResolvedActionSpan
    {
        public int Index;
        public SequenceAction Action;
        public float Start;
        public float Duration;
        public float End => Start + Duration;
    }

    internal sealed class LaneRuntimeState
    {
        public string ActiveBodyActionId;
        public ActionType? ActiveBodyType;
        public string ActiveExpressionId;
        public string ActiveGestureId;
        public int ActiveActionIndex = -1;

        public string ActiveExpressionLabel = "Default";
        public string ActiveGestureLabel = "Default";
        public string ActiveBodyLabel = "Idle";
    }

    internal sealed class SequencePlayer
    {
        private readonly StudioScanner _scanner;
        private readonly LightingController _lighting;
        private readonly ExpressionController _expressions;
        private readonly PoseController _poses;
        private readonly AnimationController _animations;

        private readonly Dictionary<string, LaneRuntimeState> _laneStates = new Dictionary<string, LaneRuntimeState>();
        private readonly Dictionary<int, LightSnapshot> _initialLights = new Dictionary<int, LightSnapshot>();
        private EnvSnapshot _initialEnv;
        private bool _capturedBaseline;

        public SequenceProject Project { get; private set; }
        public bool IsPlaying { get; private set; }
        public bool IsPaused { get; private set; }
        public bool IsDrivenByTimeline { get; private set; }
        public float CurrentTime { get; private set; }
        public float TotalDuration { get; private set; }
        public string LastTransitionNote { get; private set; } = "Ready.";

        public SequencePlayer(
            StudioScanner scanner,
            LightingController lighting,
            ExpressionController expressions,
            PoseController poses,
            AnimationController animations)
        {
            _scanner = scanner;
            _lighting = lighting;
            _expressions = expressions;
            _poses = poses;
            _animations = animations;
        }

        public void SetProject(SequenceProject project)
        {
            Stop();
            Project = project ?? new SequenceProject();
            RecalculateTotalDuration();
        }

        public float RecalculateTotalDuration()
        {
            if (Project == null) { TotalDuration = 0f; return 0f; }

            float maxEnd = 0f;
            maxEnd = Mathf.Max(maxEnd, GetLaneDuration(Project.LightingLane));
            maxEnd = Mathf.Max(maxEnd, GetLaneDuration(Project.EnvironmentLane));
            for (int i = 0; i < Project.CharacterLanes.Count; i++)
                maxEnd = Mathf.Max(maxEnd, GetLaneDuration(Project.CharacterLanes[i]));

            TotalDuration = maxEnd;
            return TotalDuration;
        }

        public string ComputeBakeSignature()
        {
            if (Project == null) return "";
            var sb = new StringBuilder(128);
            sb.Append(TotalDuration.ToString("0.###", CultureInfo.InvariantCulture)).Append('|');
            sb.Append(Project.PlaybackSpeed.ToString("0.###", CultureInfo.InvariantCulture)).Append('|');
            AppendLaneSig(sb, Project.LightingLane);
            AppendLaneSig(sb, Project.EnvironmentLane);
            for (int i = 0; i < Project.CharacterLanes.Count; i++)
                AppendLaneSig(sb, Project.CharacterLanes[i]);
            return sb.ToString();
        }
        
        private static void AppendLaneSig(StringBuilder sb, ActionLane lane)
        {
            if (lane == null) return;
            sb.Append(lane.TargetObjectKey).Append(':');
            for (int i = 0; i < lane.Actions.Count; i++)
            {
                var a = lane.Actions[i];
                sb.Append(a.Id).Append(',').Append((int)a.DurationMode).Append(',')
                  .Append(a.DurationSeconds.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                  .Append(a.AnimSpeed.ToString("0.##", CultureInfo.InvariantCulture)).Append(';');
            }
            sb.Append('|');
        }
        
        public float ResolveActionDuration(SequenceAction act, bool isLastInLane)
        {
            if (act == null) return 0f;
            if (act.Type == ActionType.Wait)
                return Mathf.Max(0f, act.DurationSeconds);

            switch (act.DurationMode)
            {
                case DurationMode.InstantApply:
                    return 0f;
                case DurationMode.AutoFromAnimation:
                {
                    var m = AnimationLengthCache.Get(act.AnimationKey);
                    float rawLen = m != null && !m.IsPose ? m.Length : (act.DurationSeconds > 0.05f ? act.DurationSeconds : 3.0f);
                    float spd = Mathf.Max(0.1f, act.AnimSpeed);
                    return Mathf.Max(0.15f, rawLen / spd);
                }
                case DurationMode.HoldUntilNext:
                    return isLastInLane ? 0f : Mathf.Max(0.15f, act.DurationSeconds > 0.05f ? act.DurationSeconds : 3.0f);
                default:
                    return Mathf.Max(0f, act.DurationSeconds);
            }
        }

        public List<ResolvedActionSpan> ResolveLane(ActionLane lane)
        {
            var spans = new List<ResolvedActionSpan>();
            if (lane == null || lane.Actions == null) return spans;

            float cursor = 0f;
            for (int i = 0; i < lane.Actions.Count; i++)
            {
                var act = lane.Actions[i];
                bool isLast = i == lane.Actions.Count - 1;
                float dur = ResolveActionDuration(act, isLast);
                spans.Add(new ResolvedActionSpan
                {
                    Index = i,
                    Action = act,
                    Start = cursor,
                    Duration = dur
                });
                cursor += dur;
            }
            return spans;
        }

        public float GetLaneDuration(ActionLane lane)
        {
            var spans = ResolveLane(lane);
            if (spans.Count == 0) return 0f;
            return spans[spans.Count - 1].End;
        }

        public LaneRuntimeState GetLaneState(string laneId)
        {
            if (string.IsNullOrEmpty(laneId)) return null;
            return _laneStates.TryGetValue(laneId, out var st) ? st : null;
        }

        public void Play()
        {
            if (Project == null) return;
            IsDrivenByTimeline = false;
            EnsureTargetsReady();
            RecalculateTotalDuration();

            if (!IsPlaying && !IsPaused)
            {
                if (!_capturedBaseline)
                    CaptureBaseline();
                _laneStates.Clear();
                CurrentTime = 0f;
            }
            else if (TotalDuration > 0.01f && CurrentTime >= TotalDuration)
            {
                _laneStates.Clear();
                CurrentTime = 0f;
            }

            IsPlaying = true;
            IsPaused = false;
            LastTransitionNote = "Playing sequence.";
            EvaluateAt(CurrentTime, isFrameLocked: false);
        }

        public void Pause()
        {
            if (!IsPlaying) return;
            IsPlaying = false;
            IsPaused = true;
            SetAllCharacterAnimSpeeds(0f);
            LastTransitionNote = "Paused.";
        }

        public void Stop()
        {
            IsPlaying = false;
            IsPaused = false;
            IsDrivenByTimeline = false;
            CurrentTime = 0f;
            _laneStates.Clear();
            SetAllCharacterAnimSpeeds(1f);

            if (_capturedBaseline)
            {
                RestoreBaseline();
                _capturedBaseline = false;
            }

            LastTransitionNote = "Stopped (scene lighting & environment restored).";
        }

        public void Scrub(float targetTime)
        {
            if (Project == null) return;
            IsDrivenByTimeline = false;
            EnsureTargetsReady();
            RecalculateTotalDuration();
            if (!_capturedBaseline) CaptureBaseline();

            CurrentTime = Mathf.Clamp(targetTime, 0f, Mathf.Max(0.01f, TotalDuration));
            if (IsPlaying)
            {
                IsPlaying = false;
                IsPaused = true;
            }
            EvaluateAt(CurrentTime, isFrameLocked: true);
            SetAllCharacterAnimSpeeds(0f);
        }

        /// <summary>
        /// Called every frame by Timeline 1.5.6 during live Timeline playback, Timeline scrubbing, or VideoExport 2.1.1 rendering.
        /// Evaluates animations, poses, expressions, gestures, lights, and fog deterministically at exact time t.
        /// </summary>
        public void EvaluateExternalTime(float targetTime)
        {
            if (Project == null || Project.IsEmpty()) return;

            if (IsPlaying)
            {
                IsPlaying = false;
                IsPaused = false;
            }

            if (!IsDrivenByTimeline)
            {
                EnsureTargetsReady();
                RecalculateTotalDuration();
                if (!_capturedBaseline) CaptureBaseline();
                _laneStates.Clear();
                IsDrivenByTimeline = true;
            }

            float clamped = Mathf.Clamp(targetTime, 0f, Mathf.Max(0.01f, TotalDuration));
            CurrentTime = clamped;
            EvaluateAt(clamped, isFrameLocked: true);
            SetAllCharacterAnimSpeeds(0f);
        }

        public void Update(float dt)
        {
            if (!IsPlaying || Project == null) return;

            RecalculateTotalDuration();
            float speed = Mathf.Clamp(Project.PlaybackSpeed, 0.1f, 5.0f);
            CurrentTime += dt * speed;

            if (TotalDuration <= 0.01f)
            {
                EvaluateAt(0f, isFrameLocked: false);
                IsPlaying = false;
                return;
            }

            if (CurrentTime >= TotalDuration)
            {
                if (Project.Loop)
                {
                    CurrentTime = 0f;
                    _laneStates.Clear();
                    EvaluateAt(0f, isFrameLocked: false);
                    return;
                }
                else
                {
                    CurrentTime = TotalDuration;
                    EvaluateAt(CurrentTime, isFrameLocked: false);
                    IsPlaying = false;
                    IsPaused = false;
                    SetAllCharacterAnimSpeeds(1f);
                    LastTransitionNote = "Sequence finished (click Stop to restore pre-play lighting/fog).";
                    return;
                }
            }

            EvaluateAt(CurrentTime, isFrameLocked: false);
        }

        private void EnsureTargetsReady()
        {
            if (Project == null) return;
            _scanner.RefreshSceneObjects();

            bool missingLight = Project.LightingLane != null && Project.LightingLane.Actions.Any(a =>
                a.Type == ActionType.Light &&
                !_scanner.Lights.Any(l => l.ObjectKey == a.TargetLightObjectKey && StudioReflect.TryGetValidLight(l.ObjectKey, l.Light, out _)));

            bool missingChar = Project.CharacterLanes.Any(lane =>
                lane.Actions.Count > 0 &&
                !_scanner.Characters.Any(c => c.ObjectKey == lane.TargetObjectKey && StudioReflect.IsValidCharacter(c.ObjectKey, c.Char)));

            if (missingLight || missingChar)
            {
                int spawned = SequenceStorage.AutoBindToScene(Project, _scanner, _lighting, spawnMissingLights: true);
                if (spawned > 0)
                    LastTransitionNote = $"Auto-spawned {spawned} missing light(s) for sequence.";
            }
        }

        private void CaptureBaseline()
        {
            _initialLights.Clear();
            foreach (var l in _scanner.Lights)
            {
                if (StudioReflect.TryGetValidLight(l.ObjectKey, l.Light, out _))
                    _initialLights[l.ObjectKey] = _lighting.CaptureLight(l.Light);
            }
            _initialEnv = _lighting.CaptureEnvironment();
            _capturedBaseline = true;
        }

        private void RestoreBaseline()
        {
            _lighting.ApplyEnvSnapshot(_initialEnv);
            foreach (var kv in _initialLights)
            {
                var entry = _scanner.Lights.FirstOrDefault(l => l.ObjectKey == kv.Key);
                if (entry != null)
                    _lighting.ApplyLightSnapshot(entry.ObjectKey, entry.Light, kv.Value);
            }
        }

        private void EvaluateAt(float t, bool isFrameLocked)
        {
            EvaluateLightingLane(t);
            EvaluateEnvironmentLane(t);

            for (int i = 0; i < Project.CharacterLanes.Count; i++)
                EvaluateCharacterLane(Project.CharacterLanes[i], t, isFrameLocked);
        }

        private void EvaluateLightingLane(float t)
        {
            var lane = Project.LightingLane;
            if (lane == null || lane.Actions.Count == 0) return;

            var spans = ResolveLane(lane);
            var st = GetOrCreateLaneState(lane.LaneId);
            st.ActiveActionIndex = -1;

            var byLight = new Dictionary<int, List<ResolvedActionSpan>>();
            for (int i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                if (t >= sp.Start && (t <= sp.End || sp.Duration <= 0.001f))
                    st.ActiveActionIndex = sp.Index;

                if (sp.Action.Type != ActionType.Light) continue;
                int key = sp.Action.TargetLightObjectKey;
                if (!byLight.TryGetValue(key, out var list))
                {
                    list = new List<ResolvedActionSpan>();
                    byLight[key] = list;
                }
                list.Add(sp);
            }

            foreach (var kv in byLight)
            {
                var lightEntry = _scanner.Lights.FirstOrDefault(l => l.ObjectKey == kv.Key);
                if (lightEntry == null || !StudioReflect.TryGetValidLight(lightEntry.ObjectKey, lightEntry.Light, out _))
                    continue;

                LightSnapshot prevSnap = _initialLights.TryGetValue(kv.Key, out var baseSnap)
                    ? baseSnap
                    : _lighting.CaptureLight(lightEntry.Light);

                ResolvedActionSpan currentSpan = null;
                foreach (var sp in kv.Value)
                {
                    if (t < sp.Start) break;
                    if (t >= sp.End)
                    {
                        prevSnap = _lighting.ActionToLightSnapshot(sp.Action, prevSnap);
                        currentSpan = sp;
                    }
                    else
                    {
                        currentSpan = sp;
                        break;
                    }
                }

                if (currentSpan == null) continue;
                var targetSnap = _lighting.ActionToLightSnapshot(currentSpan.Action, prevSnap);
                float alpha = currentSpan.Duration <= 0.001f || t >= currentSpan.End
                    ? 1f
                    : Mathf.Clamp01((t - currentSpan.Start) / currentSpan.Duration);

                _lighting.ApplyBlendedLight(lightEntry.ObjectKey, lightEntry.Light, prevSnap, targetSnap, alpha);
            }
        }

        private void EvaluateEnvironmentLane(float t)
        {
            var lane = Project.EnvironmentLane;
            if (lane == null || lane.Actions.Count == 0) return;

            var spans = ResolveLane(lane);
            var st = GetOrCreateLaneState(lane.LaneId);
            st.ActiveActionIndex = -1;

            EnvSnapshot prevSnap = _initialEnv;
            ResolvedActionSpan currentSpan = null;

            for (int i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                if (t < sp.Start) break;

                if (sp.Action.Type == ActionType.Wait)
                {
                    if (t <= sp.End) st.ActiveActionIndex = sp.Index;
                    continue;
                }

                if (sp.Action.Type != ActionType.Environment) continue;

                if (t >= sp.End)
                {
                    prevSnap = _lighting.ActionToEnvSnapshot(sp.Action, prevSnap);
                    currentSpan = sp;
                    st.ActiveActionIndex = sp.Index;
                }
                else
                {
                    currentSpan = sp;
                    st.ActiveActionIndex = sp.Index;
                    break;
                }
            }

            if (currentSpan == null) return;
            var targetSnap = _lighting.ActionToEnvSnapshot(currentSpan.Action, prevSnap);
            float alpha = currentSpan.Duration <= 0.001f || t >= currentSpan.End
                ? 1f
                : Mathf.Clamp01((t - currentSpan.Start) / currentSpan.Duration);

            _lighting.ApplyBlendedEnvironment(prevSnap, targetSnap, alpha);
        }

        private void EvaluateCharacterLane(ActionLane lane, float t, bool isFrameLocked)
        {
            if (lane == null || lane.Actions.Count == 0) return;

            var charEntry = _scanner.Characters.FirstOrDefault(c => c.ObjectKey == lane.TargetObjectKey);
            if (charEntry == null || !StudioReflect.IsValidCharacter(charEntry.ObjectKey, charEntry.Char))
                return;

            var spans = ResolveLane(lane);
            var st = GetOrCreateLaneState(lane.LaneId);

            ResolvedActionSpan latestExpr = null;
            ResolvedActionSpan latestGesture = null;
            ResolvedActionSpan activeBody = null;
            int activeIdx = -1;

            for (int i = 0; i < spans.Count; i++)
            {
                var sp = spans[i];
                if (t + 0.0001f < sp.Start) break;

                activeIdx = sp.Index;

                switch (sp.Action.Type)
                {
                    case ActionType.Expression:
                        latestExpr = sp;
                        break;
                    case ActionType.Gesture:
                        latestGesture = sp;
                        break;
                    case ActionType.Pose:
                    case ActionType.Animation:
                        activeBody = sp;
                        break;
                    case ActionType.Wait:
                        // Hold previous body, expression, and gesture cleanly during wait spacer
                        break;
                }
            }

            st.ActiveActionIndex = activeIdx;

            if (activeBody != null)
            {
                bool bodyChanged = !string.Equals(st.ActiveBodyActionId, activeBody.Action.Id, StringComparison.Ordinal);
                if (bodyChanged)
                {
                    if (activeBody.Action.Type == ActionType.Pose)
                    {
                        if (st.ActiveBodyType == ActionType.Animation)
                            LastTransitionNote = $"{charEntry.Name}: Animation → Pose (applying FK/IK)";
                        _poses.ApplyPose(charEntry.Char, activeBody.Action.PoseFilePath, out _);
                        st.ActiveBodyLabel = activeBody.Action.DisplayName;
                    }
                    else if (activeBody.Action.Type == ActionType.Animation)
                    {
                        if (st.ActiveBodyType == ActionType.Pose)
                            LastTransitionNote = $"{charEntry.Name}: Pose → Animation (released FK/IK)";
                        float effSpeed = (!isFrameLocked && IsPlaying) ? activeBody.Action.AnimSpeed * Project.PlaybackSpeed : 0f;
                        _animations.PlaySequenceAction(charEntry.Char, activeBody.Action, _scanner, effSpeed, out _);
                        st.ActiveBodyLabel = activeBody.Action.DisplayName;
                    }

                    st.ActiveBodyActionId = activeBody.Action.Id;
                    st.ActiveBodyType = activeBody.Action.Type;
                }

                if (activeBody.Action.Type == ActionType.Animation)
                {
                    float effSpeed = (!isFrameLocked && IsPlaying) ? activeBody.Action.AnimSpeed * Project.PlaybackSpeed : 0f;
                    _animations.SetSpeed(charEntry.Char, effSpeed);

                    if (isFrameLocked)
                    {
                        float elapsed = Mathf.Max(0f, t - activeBody.Start);
                        _animations.SeekToActionTime(charEntry.Char, activeBody.Action, _scanner, elapsed, activeBody.Duration);
                    }
                }
            }

            if (latestExpr != null && !string.Equals(st.ActiveExpressionId, latestExpr.Action.Id, StringComparison.Ordinal))
            {
                _expressions.ApplyExpressionAction(charEntry.ObjectKey, charEntry.Char, latestExpr.Action);
                st.ActiveExpressionId = latestExpr.Action.Id;
                st.ActiveExpressionLabel = latestExpr.Action.DisplayName;
            }

            if (latestGesture != null && !string.Equals(st.ActiveGestureId, latestGesture.Action.Id, StringComparison.Ordinal))
            {
                _expressions.ApplyGestureAction(charEntry.ObjectKey, charEntry.Char, latestGesture.Action);
                st.ActiveGestureId = latestGesture.Action.Id;
                st.ActiveGestureLabel = latestGesture.Action.DisplayName;
            }
        }

        private void SetAllCharacterAnimSpeeds(float speedMult)
        {
            if (Project == null) return;
            foreach (var lane in Project.CharacterLanes)
            {
                var charEntry = _scanner.Characters.FirstOrDefault(c => c.ObjectKey == lane.TargetObjectKey);
                if (charEntry != null && StudioReflect.IsValidCharacter(charEntry.ObjectKey, charEntry.Char))
                    _animations.SetSpeed(charEntry.Char, speedMult);
            }
        }

        private LaneRuntimeState GetOrCreateLaneState(string laneId)
        {
            if (!_laneStates.TryGetValue(laneId, out var st))
            {
                st = new LaneRuntimeState();
                _laneStates[laneId] = st;
            }
            return st;
        }
    }
}