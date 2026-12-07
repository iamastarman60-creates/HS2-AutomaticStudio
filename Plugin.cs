using BepInEx;
using BepInEx.Logging;
using KKAPI;
using KKAPI.Studio;
using KKAPI.Studio.SaveLoad;
using AutomaticStudio.Controllers;
using AutomaticStudio.Core;
using AutomaticStudio.Data;
using AutomaticStudio.Scanners;
using AutomaticStudio.UI;
using UnityEngine;

namespace AutomaticStudio
{
    [BepInPlugin(GUID, PluginName, Version)]
    [BepInProcess("StudioNEOV2")]
    [BepInDependency(KoikatuAPI.GUID, KoikatuAPI.VersionConst)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string GUID = "com.iamastarman60-creates.hs2.automaticstudio";
        public const string PluginName = "Automatic Studio";
        public const string Version = "1.0.0";

        internal static ManualLogSource Log { get; private set; }
        internal static Plugin Instance { get; private set; }
        internal static StudioScanner Scanner { get; private set; }
        internal static LightingController Lighting { get; private set; }
        internal static ExpressionController Expressions { get; private set; }
        internal static PoseController Poses { get; private set; }
        internal static AnimationController Animations { get; private set; }
        internal static SequencePlayer Player { get; private set; }
        internal static SequenceProject CurrentProject { get; private set; }

        private MainWindow _window;
        private Texture2D _toolbarIcon;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            InputGuard.Install(GUID);
            CurrentProject = new SequenceProject();
            Scanner = new StudioScanner();
            Lighting = new LightingController();
            Expressions = new ExpressionController();
            Poses = new PoseController();
            Animations = new AnimationController();
            Player = new SequencePlayer(Scanner, Lighting, Expressions, Poses, Animations);
            Player.SetProject(CurrentProject);

            _window = new MainWindow(Scanner, Lighting, Expressions, Poses, Animations, Player);

            StudioSaveLoadApi.RegisterExtraBehaviour<SequenceSceneController>(GUID);

            _toolbarIcon = IconFactory.CreateCameraIcon();
            ToolbarButton.Add(this, "automatic_studio", "Automatic Studio", _toolbarIcon, () =>
            {
                _window.Toggle();
                if (_window.IsVisible)
                    Scanner.RefreshAll();
            });

            StudioAPI.StudioLoadedChanged += (_, __) =>
            {
                if (StudioAPI.StudioLoaded)
                {
                    Lighting.CaptureStudioDefaultEnvironment();
                    Scanner.RefreshAll();
                    TimelineBridge.TryRegister();
                    Log.LogInfo($"Automatic Studio v{Version} ready. Found {Scanner.Animations.Count} animations, {Scanner.Poses.Count} poses. Timeline bridge: {(TimelineBridge.IsAvailable ? "Active" : "Not Found")}.");
                }
            };

            Log.LogInfo($"{PluginName} v{Version} initialized.");
        }

        internal static void LoadProject(SequenceProject project, bool autoBindScene, string statusMsg = null)
        {
            Player?.Stop();
            CurrentProject = project ?? new SequenceProject();

            if (autoBindScene)
            {
                Scanner.RefreshSceneObjects();
                int spawned = SequenceStorage.AutoBindToScene(CurrentProject, Scanner, Lighting, spawnMissingLights: true);
                if (spawned > 0 && !string.IsNullOrEmpty(statusMsg))
                    statusMsg += $" (spawned {spawned} missing light(s))";
            }

            Player.SetProject(CurrentProject);
            Instance?._window?.SyncEnvironmentFromScene();

            if (!string.IsNullOrEmpty(statusMsg))
                Instance?._window?.SetStatus(statusMsg);
        }

        internal static void AppendProject(SequenceProject incoming, string presetLabel)
        {
            if (incoming == null) return;
            Player?.Stop();
            Scanner.RefreshSceneObjects();

            string summary = SequenceStorage.AppendProject(CurrentProject, incoming, Player, Scanner, Lighting);
            Player.RecalculateTotalDuration();
            Instance?._window?.SyncEnvironmentFromScene();
            Instance?._window?.SetStatus($"Appended '{presetLabel}': {summary}");
        }

        private void Update()
        {
            AnimationLengthCache.Tick();
            Player?.Update(Mathf.Min(Time.deltaTime, 0.1f));
            if (_window != null && _window.IsVisible)
                _window.UpdateSync();
        }

        private void LateUpdate()
        {
            Expressions?.ApplyLateUpdate();
        }

        private void OnGUI()
        {
            _window?.OnGUI();
        }

        private void OnDestroy()
        {
            Player?.Stop();
            InputGuard.Set(_window, false);
            AnimationLengthCache.Flush();
            if (_toolbarIcon != null)
                Destroy(_toolbarIcon);
        }
    }
}