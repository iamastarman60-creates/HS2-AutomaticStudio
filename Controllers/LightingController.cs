using System;
using AutomaticStudio.Core;
using AutomaticStudio.Data;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Controllers
{
    internal struct LightSnapshot
    {
        public bool Enabled;
        public Vector3 Pos;
        public Vector3 Rot;
        public Color Color;
        public float Intensity;
        public float Range;
        public float SpotAngle;
    }

    internal struct EnvSnapshot
    {
        public Color AmbientColor;
        public float AmbientIntensity;
        public bool EnableFog;
        public Color FogColor;
        public float FogDensity;
        public float ShadowDistance;
    }

    internal sealed class LightingController
    {
        private EnvSnapshot _studioDefaultEnv;
        private bool _hasStudioDefaultEnv;

        public void CaptureStudioDefaultEnvironment()
        {
            if (_hasStudioDefaultEnv) return;
            _studioDefaultEnv = CaptureEnvironment();
            _hasStudioDefaultEnv = true;
        }

        public void ResetToStudioDefaultEnvironment()
        {
            if (_hasStudioDefaultEnv)
            {
                ApplyEnvSnapshot(_studioDefaultEnv);
            }
            else
            {
                ApplyEnvironment(new Color(0.45f, 0.45f, 0.48f), 1.0f, false, new Color(0.5f, 0.5f, 0.5f), 0.01f, 120f);
            }
        }

        public OCILight SpawnLight(int lightNo)
        {
            int clamped = lightNo >= 0 && lightNo <= 2 ? lightNo : 2;
            try
            {
                var res = StudioReflect.InvokeStatic(typeof(AddObjectLight), "Add", clamped) as OCILight;
                if (res != null) return res;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"SpawnLight({clamped}) failed: {ex.Message}");
            }
            return null;
        }

        public void SetTransform(OCILight oci, Vector3 pos, Vector3 eulerRot)
        {
            if (oci == null || oci.guideObject == null) return;
            oci.guideObject.changeAmount.pos = pos;
            oci.guideObject.changeAmount.rot = eulerRot;
        }

        public void AimAtCharacter(OCILight oci, OCIChar target, float heightOffset = 1.45f)
        {
            if (oci == null || target == null || target.charInfo == null || oci.guideObject == null) return;
            Vector3 lookTarget = GetCharacterFocusPoint(target, heightOffset);
            Vector3 dir = lookTarget - oci.guideObject.changeAmount.pos;
            if (dir.sqrMagnitude < 0.0001f) return;
            oci.guideObject.changeAmount.rot = Quaternion.LookRotation(dir.normalized, Vector3.up).eulerAngles;
        }

        public void SetLightProperties(OCILight oci, bool enabled, Color color, float intensity, float range, float spotAngle)
        {
            if (oci == null) return;
            Light l;
            try { l = oci.light; }
            catch { return; }
            if (l == null) return;

            if (!StudioReflect.InvokeFirst(oci, "SetEnable", enabled))
                l.enabled = enabled;
            if (!StudioReflect.InvokeFirst(oci, "SetColor", color))
                l.color = color;
            if (!StudioReflect.InvokeFirst(oci, "SetIntensity", intensity))
                l.intensity = intensity;

            if (l.type == LightType.Point || l.type == LightType.Spot)
            {
                if (!StudioReflect.InvokeFirst(oci, "SetRange", range))
                    l.range = range;
            }

            if (l.type == LightType.Spot)
            {
                if (!StudioReflect.InvokeFirst(oci, "SetSpotAngle", spotAngle))
                    l.spotAngle = spotAngle;
            }
        }

        public LightSnapshot CaptureLight(OCILight oci)
        {
            var snap = new LightSnapshot
            {
                Enabled = true,
                Color = Color.white,
                Intensity = 1f,
                Range = 10f,
                SpotAngle = 45f
            };
            if (oci == null) return snap;
            if (oci.guideObject != null)
            {
                snap.Pos = oci.guideObject.changeAmount.pos;
                snap.Rot = oci.guideObject.changeAmount.rot;
            }
            try
            {
                var l = oci.light;
                if (l != null)
                {
                    snap.Enabled = l.enabled;
                    snap.Color = l.color;
                    snap.Intensity = l.intensity;
                    snap.Range = l.range;
                    snap.SpotAngle = l.spotAngle;
                }
            }
            catch { }
            return snap;
        }

        public LightSnapshot ActionToLightSnapshot(SequenceAction act, LightSnapshot fallback)
        {
            return new LightSnapshot
            {
                Enabled = act.LightEnabled,
                Pos = ToVec3(act.LightPosition, fallback.Pos),
                Rot = ToVec3(act.LightRotation, fallback.Rot),
                Color = ToColor(act.LightColorRgba, fallback.Color),
                Intensity = act.LightIntensity,
                Range = act.LightRange,
                SpotAngle = act.LightSpotAngle
            };
        }

        public void ApplyLightSnapshot(int objectKey, OCILight oci, LightSnapshot snap)
        {
            if (!StudioReflect.TryGetValidLight(objectKey, oci, out _)) return;
            SetTransform(oci, snap.Pos, snap.Rot);
            SetLightProperties(oci, snap.Enabled, snap.Color, snap.Intensity, snap.Range, snap.SpotAngle);
        }

        public void ApplyBlendedLight(int objectKey, OCILight oci, LightSnapshot from, LightSnapshot to, float t)
        {
            if (!StudioReflect.TryGetValidLight(objectKey, oci, out _)) return;
            t = Mathf.Clamp01(t);

            Vector3 pos = Vector3.Lerp(from.Pos, to.Pos, t);
            Vector3 rot = Quaternion.Slerp(Quaternion.Euler(from.Rot), Quaternion.Euler(to.Rot), t).eulerAngles;
            Color col = Color.Lerp(from.Color, to.Color, t);
            float intensity = Mathf.Lerp(from.Intensity, to.Intensity, t);
            float range = Mathf.Lerp(from.Range, to.Range, t);
            float spot = Mathf.Lerp(from.SpotAngle, to.SpotAngle, t);
            bool enabled = t < 0.01f ? from.Enabled : to.Enabled;

            SetTransform(oci, pos, rot);
            SetLightProperties(oci, enabled, col, intensity, range, spot);
        }

        public EnvSnapshot CaptureEnvironment()
        {
            return new EnvSnapshot
            {
                AmbientColor = RenderSettings.ambientLight,
                AmbientIntensity = RenderSettings.ambientIntensity,
                EnableFog = RenderSettings.fog,
                FogColor = RenderSettings.fogColor,
                FogDensity = RenderSettings.fogDensity,
                ShadowDistance = QualitySettings.shadowDistance
            };
        }

        public EnvSnapshot ActionToEnvSnapshot(SequenceAction act, EnvSnapshot fallback)
        {
            return new EnvSnapshot
            {
                AmbientColor = ToColor(act.AmbientColorRgba, fallback.AmbientColor),
                AmbientIntensity = act.AmbientIntensity,
                EnableFog = act.EnableFog,
                FogColor = ToColor(act.FogColorRgba, fallback.FogColor),
                FogDensity = act.FogDensity,
                ShadowDistance = act.ShadowDistance
            };
        }

        public void ApplyEnvSnapshot(EnvSnapshot snap)
        {
            ApplyEnvironment(
                snap.AmbientColor,
                snap.AmbientIntensity,
                snap.EnableFog,
                snap.FogColor,
                snap.FogDensity,
                snap.ShadowDistance);
        }

        public void ApplyBlendedEnvironment(EnvSnapshot from, EnvSnapshot to, float t)
        {
            t = Mathf.Clamp01(t);
            Color amb = Color.Lerp(from.AmbientColor, to.AmbientColor, t);
            float ambInt = Mathf.Lerp(from.AmbientIntensity, to.AmbientIntensity, t);
            Color fogCol = Color.Lerp(from.FogColor, to.FogColor, t);
            float fromDens = from.EnableFog ? from.FogDensity : 0f;
            float toDens = to.EnableFog ? to.FogDensity : 0f;
            float fogDens = Mathf.Lerp(fromDens, toDens, t);
            bool fogOn = (from.EnableFog || to.EnableFog) && fogDens > 0.0001f;
            float shadow = Mathf.Lerp(from.ShadowDistance, to.ShadowDistance, t);

            ApplyEnvironment(amb, ambInt, fogOn, fogCol, fogDens, shadow);
        }

        public void ApplyAutoRig(string presetName, OCIChar target)
        {
            Vector3 focus = GetCharacterFocusPoint(target, 1.45f);
            Vector3 fwd = target != null && target.charInfo != null ? target.charInfo.transform.forward : Vector3.forward;
            Vector3 right = target != null && target.charInfo != null ? target.charInfo.transform.right : Vector3.right;

            switch (presetName)
            {
                case "Front Key":
                {
                    var key = SpawnLight(2) ?? SpawnLight(1);
                    if (key != null)
                    {
                        SetTransform(key, focus + fwd * 2.4f + Vector3.up * 0.8f + right * 0.6f, Vector3.zero);
                        AimAtCharacter(key, target);
                        SetLightProperties(key, true, new Color(1.0f, 0.96f, 0.92f), 1.35f, 12f, 52f);
                    }
                    break;
                }
                case "3-Point Studio":
                {
                    var key = SpawnLight(2);
                    if (key != null)
                    {
                        SetTransform(key, focus + fwd * 2.2f + right * 1.5f + Vector3.up * 0.9f, Vector3.zero);
                        AimAtCharacter(key, target);
                        SetLightProperties(key, true, new Color(1.0f, 0.95f, 0.88f), 1.45f, 12f, 55f);
                    }
                    var fill = SpawnLight(1);
                    if (fill != null)
                    {
                        SetTransform(fill, focus + fwd * 2.0f - right * 1.8f + Vector3.up * 0.3f, Vector3.zero);
                        SetLightProperties(fill, true, new Color(0.80f, 0.88f, 1.0f), 0.70f, 10f, 60f);
                    }
                    var rim = SpawnLight(2);
                    if (rim != null)
                    {
                        SetTransform(rim, focus - fwd * 2.0f - right * 0.7f + Vector3.up * 1.2f, Vector3.zero);
                        AimAtCharacter(rim, target);
                        SetLightProperties(rim, true, new Color(0.92f, 0.96f, 1.0f), 1.80f, 10f, 45f);
                    }
                    break;
                }
                case "Dramatic Rim":
                {
                    var rim = SpawnLight(2);
                    if (rim != null)
                    {
                        SetTransform(rim, focus - fwd * 1.8f + right * 1.4f + Vector3.up * 0.9f, Vector3.zero);
                        AimAtCharacter(rim, target);
                        SetLightProperties(rim, true, new Color(1.0f, 0.84f, 0.68f), 2.1f, 10f, 42f);
                    }
                    ApplyEnvironment(new Color(0.14f, 0.16f, 0.22f), 0.45f, false, new Color(0.08f, 0.1f, 0.14f), 0.01f, 120f);
                    break;
                }
                case "Warm Sunset":
                {
                    var sun = SpawnLight(0);
                    if (sun != null)
                    {
                        SetTransform(sun, focus + fwd * 2.5f + right * 2.0f + Vector3.up * 0.4f, Vector3.zero);
                        AimAtCharacter(sun, target);
                        SetLightProperties(sun, true, new Color(1.0f, 0.66f, 0.40f), 1.40f, 20f, 60f);
                    }
                    ApplyEnvironment(new Color(0.62f, 0.42f, 0.34f), 0.95f, true, new Color(0.70f, 0.46f, 0.32f), 0.006f, 140f);
                    break;
                }
                case "Cool Night":
                {
                    var moon = SpawnLight(0);
                    if (moon != null)
                    {
                        SetTransform(moon, focus + fwd * 1.5f - right * 2.0f + Vector3.up * 2.2f, Vector3.zero);
                        AimAtCharacter(moon, target);
                        SetLightProperties(moon, true, new Color(0.55f, 0.72f, 1.0f), 0.95f, 20f, 60f);
                    }
                    ApplyEnvironment(new Color(0.16f, 0.22f, 0.36f), 0.55f, true, new Color(0.10f, 0.14f, 0.24f), 0.012f, 100f);
                    break;
                }
            }
        }

        public void ApplyEnvironment(Color ambientColor, float ambientIntensity, bool fogEnabled, Color fogColor, float fogDensity, float shadowDistance)
        {
            RenderSettings.ambientLight = ambientColor;
            RenderSettings.ambientIntensity = Mathf.Clamp(ambientIntensity, 0f, 4f);
            RenderSettings.fog = fogEnabled;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = Mathf.Clamp(fogDensity, 0f, 0.2f);
            QualitySettings.shadowDistance = Mathf.Clamp(shadowDistance, 10f, 500f);
        }

        public SequenceAction SnapshotLightAction(OCILight oci, int objectKey, string label, DurationMode mode, float durationSec)
        {
            Vector3 pos = oci.guideObject != null ? oci.guideObject.changeAmount.pos : Vector3.zero;
            Vector3 rot = oci.guideObject != null ? oci.guideObject.changeAmount.rot : Vector3.zero;
            Color c = oci.light.color;
            int kindNo = oci.light.type == LightType.Directional ? 0 : oci.light.type == LightType.Point ? 1 : 2;

            return new SequenceAction
            {
                Type = ActionType.Light,
                DisplayName = label,
                DurationMode = mode,
                DurationSeconds = durationSec,
                TargetLightObjectKey = objectKey,
                LightKindNo = kindNo,
                LightEnabled = oci.light.enabled,
                LightIntensity = oci.light.intensity,
                LightRange = oci.light.range,
                LightSpotAngle = oci.light.spotAngle,
                LightPosition = new[] { pos.x, pos.y, pos.z },
                LightRotation = new[] { rot.x, rot.y, rot.z },
                LightColorRgba = new[] { c.r, c.g, c.b, c.a }
            };
        }

        public SequenceAction SnapshotEnvironmentAction(string label, DurationMode mode, float durationSec)
        {
            Color amb = RenderSettings.ambientLight;
            Color fog = RenderSettings.fogColor;
            return new SequenceAction
            {
                Type = ActionType.Environment,
                DisplayName = label,
                DurationMode = mode,
                DurationSeconds = durationSec,
                EnvironmentPresetName = label,
                AmbientColorRgba = new[] { amb.r, amb.g, amb.b, amb.a },
                AmbientIntensity = RenderSettings.ambientIntensity,
                EnableFog = RenderSettings.fog,
                FogColorRgba = new[] { fog.r, fog.g, fog.b, fog.a },
                FogDensity = RenderSettings.fogDensity,
                ShadowDistance = QualitySettings.shadowDistance
            };
        }

        private static Vector3 ToVec3(float[] a, Vector3 fb) =>
            a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : fb;

        private static Color ToColor(float[] a, Color fb) =>
            a != null && a.Length >= 3 ? new Color(a[0], a[1], a[2], a.Length >= 4 ? a[3] : 1f) : fb;

        private static Vector3 GetCharacterFocusPoint(OCIChar target, float heightOffset)
        {
            if (target == null || target.charInfo == null)
                return new Vector3(0f, heightOffset, 0f);
            return target.charInfo.transform.position + Vector3.up * heightOffset;
        }
    }
}