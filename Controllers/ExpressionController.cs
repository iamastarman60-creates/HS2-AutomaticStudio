using System;
using System.Collections.Generic;
using AutomaticStudio.Core;
using AutomaticStudio.Data;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Controllers
{
    internal sealed class CharacterExpressionState
    {
        public OCIChar Char;
        public int EyebrowPtn;
        public int EyesPtn;
        public int MouthPtn;
        public float EyebrowOpen = 1.0f;
        public float EyesOpen = 1.0f;
        public float MouthOpen = 0.0f;
        public bool Blink = true;
        public int LeftHandPtn;
        public int RightHandPtn;

        // Granular per-blendshape overrides: "meshName::blendshapeName" -> 0..200
        public Dictionary<string, float> Overrides = new Dictionary<string, float>(StringComparer.Ordinal);
        public List<SkinnedMeshRenderer> CachedFaceMeshes = new List<SkinnedMeshRenderer>();
    }

    internal sealed class ExpressionController
    {
        private readonly Dictionary<int, CharacterExpressionState> _states = new Dictionary<int, CharacterExpressionState>();

        public CharacterExpressionState GetOrCreateState(int objectKey, OCIChar c)
        {
            if (!_states.TryGetValue(objectKey, out var st) || st.Char != c)
            {
                st = new CharacterExpressionState { Char = c };
                SyncInitialFromCharacter(st);
                RefreshFaceMeshes(st);
                _states[objectKey] = st;
            }
            return st;
        }

        private static void SyncInitialFromCharacter(CharacterExpressionState st)
        {
            if (st.Char == null) return;

            if (st.Char.oiCharInfo != null)
                st.MouthOpen = st.Char.oiCharInfo.mouthOpen;

            var status = StudioReflect.GetMember<object>(st.Char.charInfo, "fileStatus", null);
            if (status != null)
            {
                st.EyebrowPtn = StudioReflect.GetMember(status, "eyebrowPtn", st.EyebrowPtn);
                st.EyesPtn = StudioReflect.GetMember(status, "eyesPtn", st.EyesPtn);
                st.MouthPtn = StudioReflect.GetMember(status, "mouthPtn", st.MouthPtn);
                st.EyebrowOpen = StudioReflect.GetMember(status, "eyebrowOpenMax", st.EyebrowOpen);
                st.EyesOpen = StudioReflect.GetMember(status, "eyesOpenMax", st.EyesOpen);
                st.Blink = StudioReflect.GetMember(status, "eyesBlink", st.Blink);
            }
        }

        public void RefreshFaceMeshes(CharacterExpressionState st)
        {
            st.CachedFaceMeshes.Clear();
            if (st.Char == null || st.Char.charInfo == null) return;

            var renderers = st.Char.charInfo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in renderers)
            {
                if (smr != null && smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0)
                    st.CachedFaceMeshes.Add(smr);
            }
        }

        public void GetPatternCounts(OCIChar c, out int eyebrows, out int eyes, out int mouth)
        {
            eyebrows = 24;
            eyes = 30;
            mouth = 30;
            if (c == null || c.charInfo == null) return;

            eyebrows = StudioReflect.GetMaxPatternCount(c.charInfo, "eyebrowCtrl", 24);
            eyes = StudioReflect.GetMaxPatternCount(c.charInfo, "eyesCtrl", 30);
            mouth = StudioReflect.GetMaxPatternCount(c.charInfo, "mouthCtrl", 30);
        }

        public void ApplyNativeFace(CharacterExpressionState st)
        {
            if (st?.Char == null || st.Char.charInfo == null) return;
            var ci = st.Char.charInfo;

            if (!StudioReflect.InvokeFirst(st.Char, "ChangeEyebrowPtn", st.EyebrowPtn))
                StudioReflect.InvokeFirst(ci, "ChangeEyebrowPtn", st.EyebrowPtn, true);

            if (!StudioReflect.InvokeFirst(st.Char, "ChangeEyesPtn", st.EyesPtn))
                StudioReflect.InvokeFirst(ci, "ChangeEyesPtn", st.EyesPtn, true);

            if (!StudioReflect.InvokeFirst(st.Char, "ChangeMouthPtn", st.MouthPtn))
                StudioReflect.InvokeFirst(ci, "ChangeMouthPtn", st.MouthPtn, true);

            var browCtrl = StudioReflect.GetMember<object>(ci, "eyebrowCtrl", null);
            if (browCtrl != null)
            {
                StudioReflect.SetMember(browCtrl, "OpenMax", st.EyebrowOpen);
                StudioReflect.SetMember(browCtrl, "FixedRate", st.EyebrowOpen < 0.995f ? st.EyebrowOpen : -1f);
            }
            StudioReflect.InvokeFirst(ci, "ChangeEyebrowOpenMax", st.EyebrowOpen);

            if (!StudioReflect.InvokeFirst(st.Char, "ChangeEyesOpen", st.EyesOpen))
                StudioReflect.InvokeFirst(ci, "ChangeEyesOpenMax", st.EyesOpen);
            if (!StudioReflect.InvokeFirst(st.Char, "ChangeBlink", st.Blink))
                StudioReflect.InvokeFirst(ci, "ChangeEyesBlinkFlag", st.Blink);

            StudioReflect.InvokeFirst(st.Char, "ChangeMouthOpen", st.MouthOpen);
            var mouthCtrl = StudioReflect.GetMember<object>(ci, "mouthCtrl", null);
            if (mouthCtrl != null)
            {
                StudioReflect.SetMember(mouthCtrl, "OpenMax", 1.0f);
                StudioReflect.SetMember(mouthCtrl, "FixedRate", st.MouthOpen);
            }
        }

        public void ApplyHandGestures(CharacterExpressionState st)
        {
            if (st?.Char == null) return;
            StudioReflect.InvokeFirst(st.Char, "ChangeHandAnime", 0, st.LeftHandPtn);
            StudioReflect.InvokeFirst(st.Char, "ChangeHandAnime", 1, st.RightHandPtn);
        }

        public void ClearOverrides(CharacterExpressionState st)
        {
            if (st == null) return;
            st.Overrides.Clear();
            ApplyNativeFace(st);
        }

        public void ApplyExpressionAction(int objectKey, OCIChar c, SequenceAction act)
        {
            if (c == null || act == null) return;
            var st = GetOrCreateState(objectKey, c);
            if (act.EyebrowPattern >= 0) st.EyebrowPtn = act.EyebrowPattern;
            if (act.EyesPattern >= 0) st.EyesPtn = act.EyesPattern;
            if (act.MouthPattern >= 0) st.MouthPtn = act.MouthPattern;
            st.EyebrowOpen = act.EyebrowOpenMax;
            st.EyesOpen = act.EyesOpenMax;
            st.MouthOpen = act.MouthOpenMax;
            st.Blink = act.BlinkEnabled;
            st.Overrides.Clear();
            if (act.BlendshapeOverrides != null)
            {
                foreach (var kv in act.BlendshapeOverrides)
                    st.Overrides[kv.Key] = kv.Value;
            }
            ApplyNativeFace(st);
        }

        public void ApplyGestureAction(int objectKey, OCIChar c, SequenceAction act)
        {
            if (c == null || act == null) return;
            var st = GetOrCreateState(objectKey, c);
            if (act.LeftHandPattern >= 0) st.LeftHandPtn = act.LeftHandPattern;
            if (act.RightHandPattern >= 0) st.RightHandPtn = act.RightHandPattern;
            ApplyHandGestures(st);
        }

        public void ApplyLateUpdate()
        {
            if (_states.Count == 0) return;

            foreach (var kv in _states)
            {
                var st = kv.Value;
                if (st.Char == null || st.Char.charInfo == null || st.Overrides.Count == 0) continue;

                for (int m = 0; m < st.CachedFaceMeshes.Count; m++)
                {
                    var smr = st.CachedFaceMeshes[m];
                    if (smr == null || smr.sharedMesh == null) continue;
                    var mesh = smr.sharedMesh;
                    int count = mesh.blendShapeCount;

                    for (int i = 0; i < count; i++)
                    {
                        string fullKey = smr.name + "::" + mesh.GetBlendShapeName(i);
                        if (st.Overrides.TryGetValue(fullKey, out float forcedWeight))
                            smr.SetBlendShapeWeight(i, forcedWeight);
                    }
                }
            }
        }

        public SequenceAction SnapshotExpressionAction(CharacterExpressionState st, string label, DurationMode mode, float durationSec)
        {
            return new SequenceAction
            {
                Type = ActionType.Expression,
                DisplayName = label,
                DurationMode = mode,
                DurationSeconds = durationSec,
                EyebrowPattern = st.EyebrowPtn,
                EyesPattern = st.EyesPtn,
                MouthPattern = st.MouthPtn,
                EyebrowOpenMax = st.EyebrowOpen,
                EyesOpenMax = st.EyesOpen,
                MouthOpenMax = st.MouthOpen,
                BlinkEnabled = st.Blink,
                BlendshapeOverrides = new Dictionary<string, float>(st.Overrides, StringComparer.Ordinal)
            };
        }

        public SequenceAction SnapshotGestureAction(CharacterExpressionState st, string label, DurationMode mode, float durationSec)
        {
            return new SequenceAction
            {
                Type = ActionType.Gesture,
                DisplayName = label,
                DurationMode = mode,
                DurationSeconds = durationSec,
                LeftHandPattern = st.LeftHandPtn,
                RightHandPattern = st.RightHandPtn
            };
        }
    }
}