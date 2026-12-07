using System;
using AutomaticStudio.Data;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using Studio;

namespace AutomaticStudio.Core
{
    internal sealed class SequenceSceneController : SceneCustomFunctionController
    {
        private const string DataKey = "sequenceJson";

        protected override void OnSceneSave()
        {
            var proj = Plugin.CurrentProject;
            if (proj == null || proj.IsEmpty())
            {
                SetExtendedData(null);
                return;
            }

            try
            {
                var data = new PluginData { version = 1 };
                data.data[DataKey] = SequenceStorage.ToJson(proj);
                SetExtendedData(data);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Failed to save Automatic Studio data into Studio scene: " + ex.Message);
            }
        }

        protected override void OnSceneLoad(
            SceneOperationKind operation,
            KKAPI.Utilities.ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            if (operation == SceneOperationKind.Clear)
            {
                Plugin.LoadProject(new SequenceProject(), false, "Scene cleared — sequence reset.");
                return;
            }

            if (operation != SceneOperationKind.Load)
                return;

            var data = GetExtendedData();
            if (data == null || !data.data.TryGetValue(DataKey, out var raw) || !(raw is string json) || string.IsNullOrEmpty(json))
            {
                Plugin.LoadProject(new SequenceProject(), false);
                return;
            }

            try
            {
                var proj = SequenceStorage.FromJson(json);
                if (proj == null) return;

                // Remap saved dicKeys to the newly spawned Studio object keys
                if (loadedItems != null)
                {
                    foreach (var lane in proj.CharacterLanes)
                    {
                        if (loadedItems.TryGetValue(lane.TargetObjectKey, out var oci) && oci?.objectInfo != null)
                            lane.TargetObjectKey = oci.objectInfo.dicKey;
                    }
                    if (proj.LightingLane != null)
                    {
                        foreach (var act in proj.LightingLane.Actions)
                        {
                            if (loadedItems.TryGetValue(act.TargetLightObjectKey, out var oci) && oci?.objectInfo != null)
                                act.TargetLightObjectKey = oci.objectInfo.dicKey;
                        }
                    }
                }

                Plugin.LoadProject(proj, true, $"Restored embedded sequence '{proj.Name}' from Studio scene.");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Failed to restore Automatic Studio data from Studio scene: " + ex.Message);
            }
        }
    }
}