using System;
using System.Collections.Generic;
using System.IO;
using Studio;

namespace AutomaticStudio.Controllers
{
    internal sealed class PoseController
    {
        private readonly Dictionary<OCIChar, PauseCtrl.FileInfo> _undoSnapshots = new Dictionary<OCIChar, PauseCtrl.FileInfo>();

        public bool CanUndo(OCIChar c) => c != null && _undoSnapshots.ContainsKey(c);

        public bool ApplyPose(OCIChar c, string poseFilePath, out string status)
        {
            if (c == null || c.charInfo == null)
            {
                status = "Select a valid character first.";
                return false;
            }
            if (string.IsNullOrEmpty(poseFilePath) || !File.Exists(poseFilePath))
            {
                status = "Pose file not found on disk.";
                return false;
            }

            try
            {
                if (!_undoSnapshots.ContainsKey(c))
                    _undoSnapshots[c] = new PauseCtrl.FileInfo(c);

                if (PauseCtrl.Load(c, poseFilePath))
                {
                    status = $"Applied pose: {Path.GetFileNameWithoutExtension(poseFilePath)}";
                    return true;
                }

                status = "Studio could not load this pose onto the selected character.";
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"PoseController.ApplyPose failed: {ex.Message}");
                status = "Pose load error: " + ex.Message;
                return false;
            }
        }

        public bool UndoPose(OCIChar c, out string status)
        {
            if (c == null || !_undoSnapshots.TryGetValue(c, out var snapshot))
            {
                status = "No previous pose snapshot to restore.";
                return false;
            }

            try
            {
                snapshot.Apply(c);
                _undoSnapshots.Remove(c);
                status = "Restored previous pose.";
                return true;
            }
            catch (Exception ex)
            {
                status = "Undo pose failed: " + ex.Message;
                return false;
            }
        }
    }
}