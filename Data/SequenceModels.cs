using System;
using System.Collections.Generic;

namespace AutomaticStudio.Data
{
    public enum ActionType
    {
        Animation,
        Pose,
        Expression,
        Gesture,
        Light,
        Environment,
        Wait
    }

    public enum DurationMode
    {
        AutoFromAnimation,
        InstantApply,
        HoldUntilNext,
        CustomDuration
    }

    [Serializable]
    public sealed class SequenceAction
    {
        public string Id = Guid.NewGuid().ToString("N");
        public ActionType Type;
        public string DisplayName = string.Empty;

        public DurationMode DurationMode = DurationMode.CustomDuration;
        public float DurationSeconds = 3.0f;

        // Animation payload
        public string AnimationKey;
        public int AnimGroup;
        public int AnimCategory;
        public int AnimNo;
        public float AnimSpeed = 1.0f;
        public float AnimPattern = 0.5f;
        public bool AnimForceLoop;

        // Pose payload
        public string PoseFilePath;

        // Expression payload (persists until replaced)
        public int EyebrowPattern = -1;
        public int EyesPattern = -1;
        public int MouthPattern = -1;
        public float EyebrowOpenMax = 1.0f;
        public float EyesOpenMax = 1.0f;
        public float MouthOpenMax = 0.0f;
        public bool BlinkEnabled = true;
        public Dictionary<string, float> BlendshapeOverrides = new Dictionary<string, float>(StringComparer.Ordinal);

        // Gesture payload (persists until replaced)
        public int LeftHandPattern = -1;
        public int RightHandPattern = -1;

        // Light payload (Global Lighting Lane)
        public string LightPresetName;
        public int TargetLightObjectKey = -1;
        public int LightKindNo = -1; // 0=Directional, 1=Point, 2=Spot
        public bool LightEnabled = true;
        public float LightIntensity = 1.0f;
        public float LightRange = 10.0f;
        public float LightSpotAngle = 45.0f;
        public float[] LightPosition;
        public float[] LightRotation;
        public float[] LightColorRgba;

        // Environment payload (Global Environment Lane)
        public string EnvironmentPresetName;
        public float[] AmbientColorRgba;
        public float AmbientIntensity = 1.0f;
        public bool EnableFog;
        public float[] FogColorRgba;
        public float FogDensity = 0.01f;
        public float ShadowDistance = 120.0f;
    }

    [Serializable]
    public sealed class ActionLane
    {
        public string LaneId = Guid.NewGuid().ToString("N");
        public string Name = "New Lane";
        public bool IsGlobal;
        public int TargetObjectKey = -1;
        public List<SequenceAction> Actions = new List<SequenceAction>();
    }

    [Serializable]
    public sealed class SequenceProject
    {
        public int SchemaVersion = 1;
        public string Name = "Untitled Sequence";
        public float PlaybackSpeed = 1.0f;
        public bool Loop = true;

        public ActionLane LightingLane = new ActionLane { Name = "Scene Lighting", IsGlobal = true };
        public ActionLane EnvironmentLane = new ActionLane { Name = "Scene Environment", IsGlobal = true };
        public List<ActionLane> CharacterLanes = new List<ActionLane>();

        public bool IsEmpty()
        {
            if (LightingLane != null && LightingLane.Actions.Count > 0) return false;
            if (EnvironmentLane != null && EnvironmentLane.Actions.Count > 0) return false;
            if (CharacterLanes != null)
            {
                for (int i = 0; i < CharacterLanes.Count; i++)
                    if (CharacterLanes[i].Actions.Count > 0) return false;
            }
            return true;
        }
    }
}