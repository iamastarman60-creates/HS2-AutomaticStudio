using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AutomaticStudio.Controllers;
using AutomaticStudio.Core;
using AutomaticStudio.Data;
using AutomaticStudio.Scanners;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace AutomaticStudio.UI
{
    internal sealed class MainWindow
    {
        private const int WindowId = 847291;
        private const int PageSize = 60;

        private static readonly string[] Tabs =
        {
            "Lighting",
            "Expressions",
            "Poses",
            "Animations",
            "Sequence"
        };

        private sealed class FloatBuffer
        {
            public string Text;
            public float LastValue;
        }

        private readonly StudioScanner _scanner;
        private readonly LightingController _lighting;
        private readonly ExpressionController _expressions;
        private readonly PoseController _poses;
        private readonly AnimationController _animations;
        private readonly SequencePlayer _player;

        private readonly Dictionary<string, FloatBuffer> _floatBuffers = new Dictionary<string, FloatBuffer>(StringComparer.Ordinal);

        private Rect _rect = new Rect(100, 55, 960, 640);
        private int _activeTab;
        private int _selectedCharIndex;
        private int _selectedLightIndex;
        private ObjectCtrlInfo _lastWorkspaceSelection;

        private string _poseSearch = string.Empty;
        private int _poseFolderIndex;
        private int _posePage;

        private string _animSearch = string.Empty;
        private int _animGroupIndex;
        private int _animPage;

        private string _bsSearch = string.Empty;
        private string _status = "Ready.";

        private Vector2 _scroll;
        private Vector2 _bsScroll;
        private bool _showBlendshapes;
        private bool _showPresetsPanel;
        private List<string> _presetFiles = new List<string>();

        private float _poseQueueDuration = 3.0f;
        private bool _poseHoldUntilNext;
        private bool _exprHoldMode;
        private float _exprHoldSeconds = 4.0f;
        private float _lightActionDuration = 1.5f;
        private float _envActionDuration = 2.0f;
        private float _animPreviewSpeed = 1.0f;
        private bool _animPreviewLoop;

        private Color _envAmbient = RenderSettings.ambientLight;
        private float _envAmbientIntensity = RenderSettings.ambientIntensity;
        private bool _envFog = RenderSettings.fog;
        private Color _envFogColor = RenderSettings.fogColor;
        private float _envFogDensity = RenderSettings.fogDensity;
        private float _envShadowDist = QualitySettings.shadowDistance;

        private SequenceProject Project => Plugin.CurrentProject;
        public bool IsVisible { get; private set; }

        public MainWindow(
            StudioScanner scanner,
            LightingController lighting,
            ExpressionController expressions,
            PoseController poses,
            AnimationController animations,
            SequencePlayer player)
        {
            _scanner = scanner;
            _lighting = lighting;
            _expressions = expressions;
            _poses = poses;
            _animations = animations;
            _player = player;
        }

        public void SetStatus(string msg) => _status = msg ?? string.Empty;

        public void ClearInputBuffers() => _floatBuffers.Clear();

        public void SyncEnvironmentFromScene()
        {
            _envAmbient = RenderSettings.ambientLight;
            _envAmbientIntensity = RenderSettings.ambientIntensity;
            _envFog = RenderSettings.fog;
            _envFogColor = RenderSettings.fogColor;
            _envFogDensity = RenderSettings.fogDensity;
            _envShadowDist = QualitySettings.shadowDistance;
        }

        public void Toggle()
        {
            IsVisible = !IsVisible;
            if (!IsVisible)
            {
                _floatBuffers.Clear();
                InputGuard.Set(this, false);
            }
            else
            {
                _scanner.RefreshSceneObjects();
                SyncEnvironmentFromScene();
                _presetFiles = SequenceStorage.ListPresetFiles();
            }
        }

        public void UpdateSync()
        {
            if (_scanner.SyncSceneIfChanged())
            {
                if (_selectedCharIndex >= _scanner.Characters.Count) _selectedCharIndex = 0;
                if (_selectedLightIndex >= _scanner.Lights.Count) _selectedLightIndex = 0;
            }

            if (_player.IsPlaying || _player.IsDrivenByTimeline)
                SyncEnvironmentFromScene();

            var wsSel = StudioReflect.GetPrimaryWorkspaceSelection();
            if (!ReferenceEquals(wsSel, _lastWorkspaceSelection))
            {
                _lastWorkspaceSelection = wsSel;
                if (wsSel is OCIChar c)
                {
                    int idx = _scanner.Characters.FindIndex(x => ReferenceEquals(x.Char, c));
                    if (idx >= 0) _selectedCharIndex = idx;
                }
                else if (wsSel is OCILight l)
                {
                    int idx = _scanner.Lights.FindIndex(x => ReferenceEquals(x.Light, l));
                    if (idx >= 0) _selectedLightIndex = idx;
                }
            }
        }

        public void OnGUI()
        {
            if (!IsVisible)
            {
                InputGuard.Set(this, false);
                return;
            }

            _rect = GUI.Window(WindowId, _rect, DrawWindowSafe, "Automatic Studio  v" + Plugin.Version);

            var mouseGui = Event.current.mousePosition;
            bool hovering = _rect.Contains(mouseGui);
            bool typing = GUIUtility.keyboardControl != 0;
            InputGuard.Set(this, hovering || typing);
            if (hovering)
                IMGUIUtils.EatInputInRect(_rect);
        }

        private void ApplyWindowSize(float w, float h)
        {
            _rect.width = Mathf.Min(w, Screen.width - 24f);
            _rect.height = Mathf.Min(h, Screen.height - 24f);
            _rect.x = Mathf.Clamp(_rect.x, 8f, Mathf.Max(8f, Screen.width - _rect.width - 8f));
            _rect.y = Mathf.Clamp(_rect.y, 8f, Mathf.Max(8f, Screen.height - _rect.height - 8f));
        }

        private void DrawWindowSafe(int id)
        {
            try
            {
                DrawWindowContent();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Automatic Studio UI caught exception: " + ex.Message);
                _scanner.RefreshSceneObjects();
                GUILayout.Label("Recovered from a scene change. Re-synced scene objects.");
            }

            GUI.DragWindow(new Rect(0, 0, _rect.width, 22));
        }

        private void DrawWindowContent()
        {
            GUILayout.BeginHorizontal();
            int nextTab = GUILayout.Toolbar(_activeTab, Tabs, GUILayout.Height(26), GUILayout.ExpandWidth(true));
            if (nextTab != _activeTab)
            {
                _activeTab = nextTab;
                GUI.FocusControl(null);
                _floatBuffers.Clear();
            }
            GUILayout.Space(6);
            if (GUILayout.Button("S", GUILayout.Width(24), GUILayout.Height(26))) ApplyWindowSize(820f, 520f);
            if (GUILayout.Button("M", GUILayout.Width(24), GUILayout.Height(26))) ApplyWindowSize(960f, 640f);
            if (GUILayout.Button("L", GUILayout.Width(24), GUILayout.Height(26))) ApplyWindowSize(1160f, 780f);
            GUILayout.Space(4);
            if (GUILayout.Button("Rescan", GUILayout.Width(64), GUILayout.Height(26)))
            {
                _scanner.RefreshAll();
                SyncEnvironmentFromScene();
                _presetFiles = SequenceStorage.ListPresetFiles();
                _status = $"Rescanned at {DateTime.Now:HH:mm:ss} — {_scanner.Characters.Count} chars, {_scanner.Lights.Count} lights, {_scanner.Poses.Count} poses, {_scanner.Animations.Count} anims.";
            }
            if (GUILayout.Button("X", GUILayout.Width(26), GUILayout.Height(26)))
                Toggle();
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            DrawCharacterSelectorBar();
            GUILayout.Space(4);

            switch (_activeTab)
            {
                case 0: DrawLightingTab(); break;
                case 1: DrawExpressionsTab(); break;
                case 2: DrawPosesTab(); break;
                case 3: DrawAnimationsTab(); break;
                case 4: DrawSequenceTab(); break;
            }

            GUILayout.Space(4);
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label("- " + _status, GUILayout.ExpandWidth(true));
            if (_player.IsPlaying)
                GUILayout.Label($"- PLAYING {_player.CurrentTime.ToString("0.0", CultureInfo.InvariantCulture)}s / {_player.TotalDuration.ToString("0.0", CultureInfo.InvariantCulture)}s", GUILayout.Width(175));
            else if (_player.IsDrivenByTimeline)
                GUILayout.Label($"- TIMELINE {_player.CurrentTime.ToString("0.0", CultureInfo.InvariantCulture)}s / {_player.TotalDuration.ToString("0.0", CultureInfo.InvariantCulture)}s", GUILayout.Width(175));
            GUILayout.EndHorizontal();
        }

        private SceneCharacterEntry ActiveChar
        {
            get
            {
                if (_scanner.Characters.Count == 0) return null;
                if (_selectedCharIndex >= _scanner.Characters.Count) _selectedCharIndex = 0;
                var entry = _scanner.Characters[_selectedCharIndex];
                return StudioReflect.IsValidCharacter(entry.ObjectKey, entry.Char) ? entry : null;
            }
        }

        private void DrawCharacterSelectorBar()
        {
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label($"Active Character ({_scanner.Characters.Count}):", GUILayout.Width(145));

            if (_scanner.Characters.Count == 0)
            {
                GUILayout.Label("Add a character in Studio Workspace (auto-syncs).");
            }
            else
            {
                for (int i = 0; i < _scanner.Characters.Count; i++)
                {
                    bool selected = i == _selectedCharIndex;
                    string label = selected ? $"[ {_scanner.Characters[i].Name} ]" : _scanner.Characters[i].Name;
                    if (GUILayout.Button("- " + label, GUILayout.ExpandWidth(false)))
                    {
                        _selectedCharIndex = i;
                        _lastWorkspaceSelection = _scanner.Characters[i].Char;
                        StudioReflect.SelectInWorkspace(_scanner.Characters[i].Char);
                    }
                }
            }
            GUILayout.EndHorizontal();
        }

        // ===================================================================== TAB 1: LIGHTING & ENVIRONMENT

        private void DrawLightingTab()
        {
            _scroll = GUILayout.BeginScrollView(_scroll);

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("1-Click Auto-Rig Lighting (positions lights around active character):");
            GUILayout.BeginHorizontal();
            string[] rigs = { "Front Key", "3-Point Studio", "Dramatic Rim", "Warm Sunset", "Cool Night" };
            foreach (var rig in rigs)
            {
                if (GUILayout.Button(rig))
                {
                    _lighting.ApplyAutoRig(rig, ActiveChar?.Char);
                    _scanner.RefreshSceneObjects();
                    SyncEnvironmentFromScene();
                    _status = $"Applied auto-rig preset: {rig}";
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(4);

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Studio Lights ({_scanner.Lights.Count}):", GUILayout.Width(130));
            if (GUILayout.Button("+ Directional", GUILayout.Width(95))) SpawnAndRefreshLight(0, "Directional");
            if (GUILayout.Button("+ Point", GUILayout.Width(75))) SpawnAndRefreshLight(1, "Point");
            if (GUILayout.Button("+ Spot", GUILayout.Width(75))) SpawnAndRefreshLight(2, "Spot");
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (_scanner.Lights.Count > 0)
            {
                if (_selectedLightIndex >= _scanner.Lights.Count) _selectedLightIndex = 0;

                GUILayout.BeginHorizontal();
                for (int i = 0; i < _scanner.Lights.Count; i++)
                {
                    string lbl = i == _selectedLightIndex ? $"[ {_scanner.Lights[i].Name} #{i + 1} ]" : $"{_scanner.Lights[i].Name} #{i + 1}";
                    if (GUILayout.Button("- " + lbl, GUILayout.ExpandWidth(false)))
                    {
                        _selectedLightIndex = i;
                        _lastWorkspaceSelection = _scanner.Lights[i].Light;
                        StudioReflect.SelectInWorkspace(_scanner.Lights[i].Light);
                    }
                }
                GUILayout.EndHorizontal();

                var sel = _scanner.Lights[_selectedLightIndex];
                if (sel != null && StudioReflect.TryGetValidLight(sel.ObjectKey, sel.Light, out var light))
                {
                    var pos = sel.Light.guideObject.changeAmount.pos;
                    var rot = sel.Light.guideObject.changeAmount.rot;
                    var col = light.color;
                    bool en = light.enabled;
                    float intensity = light.intensity;
                    float range = light.range;
                    float spot = light.spotAngle;

                    GUILayout.BeginHorizontal();
                    bool newEn = GUILayout.Toggle(en, " Enabled", GUILayout.Width(90));
                    if (GUILayout.Button("Aim At Active Character", GUILayout.Width(170)) && ActiveChar != null)
                    {
                        _lighting.AimAtCharacter(sel.Light, ActiveChar.Char);
                        rot = sel.Light.guideObject.changeAmount.rot;
                        _status = $"Aimed {sel.Name} at {ActiveChar.Name}.";
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.Label("Blend(s):", GUILayout.Width(58));
                    _lightActionDuration = DrawFloatInput("light_blend", _lightActionDuration, 45, 0f, 600f);
                    if (GUILayout.Button("+ Queue Light", GUILayout.Width(110)))
                    {
                        _floatBuffers.Remove("light_blend");
                        var act = _lighting.SnapshotLightAction(
                            sel.Light,
                            sel.ObjectKey,
                            $"Light: {sel.Name} (I={intensity.ToString("0.0", CultureInfo.InvariantCulture)})",
                            _lightActionDuration <= 0.01f ? DurationMode.InstantApply : DurationMode.CustomDuration,
                            _lightActionDuration);
                        Project.LightingLane.Actions.Add(act);
                        _player.RecalculateTotalDuration();
                        _status = $"Queued {act.DisplayName} into Scene Lighting lane.";
                    }
                    GUILayout.EndHorizontal();

                    float nIntensity = DrawSliderRow("Intensity", intensity, 0f, 5f);
                    float nRange = light.type != LightType.Directional ? DrawSliderRow("Range", range, 0.5f, 40f) : range;
                    float nSpot = light.type == LightType.Spot ? DrawSliderRow("Spot Angle", spot, 5f, 150f) : spot;

                    Vector3 nPos = new Vector3(
                        DrawSliderRow("Pos X", pos.x, -15f, 15f),
                        DrawSliderRow("Pos Y", pos.y, -5f, 15f),
                        DrawSliderRow("Pos Z", pos.z, -15f, 15f));

                    Vector3 nRot = new Vector3(
                        DrawSliderRow("Rot X", rot.x, -180f, 360f),
                        DrawSliderRow("Rot Y", rot.y, -180f, 360f),
                        DrawSliderRow("Rot Z", rot.z, -180f, 360f));

                    Color nCol = new Color(
                        DrawSliderRow("Color R", col.r, 0f, 1f),
                        DrawSliderRow("Color G", col.g, 0f, 1f),
                        DrawSliderRow("Color B", col.b, 0f, 1f), 1f);

                    if ((nPos - pos).sqrMagnitude > 0.0001f || (nRot - rot).sqrMagnitude > 0.0001f)
                        _lighting.SetTransform(sel.Light, nPos, nRot);

                    if (newEn != en ||
                        Mathf.Abs(nIntensity - intensity) > 0.001f ||
                        Mathf.Abs(nRange - range) > 0.001f ||
                        Mathf.Abs(nSpot - spot) > 0.001f ||
                        nCol != col)
                    {
                        _lighting.SetLightProperties(sel.Light, newEn, nCol, nIntensity, nRange, nSpot);
                    }
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(4);

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Scene Environment (Ambient / Fog / Shadows):", GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Reset", GUILayout.Width(54)))
            {
                _lighting.ResetToStudioDefaultEnvironment();
                SyncEnvironmentFromScene();
                _status = "Reset scene environment & fog to Studio defaults.";
            }
            if (GUILayout.Button("Day", GUILayout.Width(48))) ApplyEnvPreset("Day", new Color(0.55f, 0.55f, 0.58f), 1.0f, false, Color.gray, 0.005f, 140f);
            if (GUILayout.Button("Sunset", GUILayout.Width(58))) ApplyEnvPreset("Sunset", new Color(0.62f, 0.42f, 0.34f), 0.95f, true, new Color(0.70f, 0.46f, 0.32f), 0.006f, 140f);
            if (GUILayout.Button("Night", GUILayout.Width(50))) ApplyEnvPreset("Night", new Color(0.16f, 0.22f, 0.36f), 0.55f, true, new Color(0.10f, 0.14f, 0.24f), 0.012f, 100f);
            if (GUILayout.Button("Heavy Fog", GUILayout.Width(76))) ApplyEnvPreset("Heavy Fog", new Color(0.42f, 0.45f, 0.50f), 0.8f, true, new Color(0.52f, 0.55f, 0.60f), 0.045f, 90f);
            GUILayout.EndHorizontal();

            float nAmbInt = DrawSliderRow("Ambient Int.", _envAmbientIntensity, 0f, 3f);
            Color nAmb = new Color(
                DrawSliderRow("Ambient R", _envAmbient.r, 0f, 1f),
                DrawSliderRow("Ambient G", _envAmbient.g, 0f, 1f),
                DrawSliderRow("Ambient B", _envAmbient.b, 0f, 1f), 1f);
            bool nFog = GUILayout.Toggle(_envFog, " Enable Scene Fog");
            float nFogDens = _envFog ? DrawSliderRow("Fog Density", _envFogDensity, 0f, 0.12f) : _envFogDensity;
            Color nFogCol = _envFog
                ? new Color(
                    DrawSliderRow("Fog R", _envFogColor.r, 0f, 1f),
                    DrawSliderRow("Fog G", _envFogColor.g, 0f, 1f),
                    DrawSliderRow("Fog B", _envFogColor.b, 0f, 1f), 1f)
                : _envFogColor;
            float nShadow = DrawSliderRow("Shadow Dist.", _envShadowDist, 15f, 300f);

            if (Mathf.Abs(nAmbInt - _envAmbientIntensity) > 0.001f || nAmb != _envAmbient || nFog != _envFog ||
                Mathf.Abs(nFogDens - _envFogDensity) > 0.0002f || nFogCol != _envFogColor || Mathf.Abs(nShadow - _envShadowDist) > 0.5f)
            {
                _envAmbientIntensity = nAmbInt;
                _envAmbient = nAmb;
                _envFog = nFog;
                _envFogColor = nFogCol;
                _envFogDensity = nFogDens;
                _envShadowDist = nShadow;
                _lighting.ApplyEnvironment(_envAmbient, _envAmbientIntensity, _envFog, _envFogColor, _envFogDensity, _envShadowDist);
            }

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            GUILayout.Label("Blend(s):", GUILayout.Width(58));
            _envActionDuration = DrawFloatInput("env_blend", _envActionDuration, 45, 0f, 600f);
            if (GUILayout.Button("+ Queue Environment", GUILayout.Width(150)))
            {
                _floatBuffers.Remove("env_blend");
                var act = _lighting.SnapshotEnvironmentAction(
                    _envFog ? "Env: Foggy Lighting" : "Env: Clear Lighting",
                    _envActionDuration <= 0.01f ? DurationMode.InstantApply : DurationMode.CustomDuration,
                    _envActionDuration);
                Project.EnvironmentLane.Actions.Add(act);
                _player.RecalculateTotalDuration();
                _status = $"Queued {act.DisplayName} into Scene Environment lane.";
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        private void SpawnAndRefreshLight(int no, string kind)
        {
            var spawned = _lighting.SpawnLight(no);
            _scanner.RefreshSceneObjects();
            if (spawned != null)
            {
                _selectedLightIndex = Mathf.Max(0, _scanner.Lights.FindIndex(l => l.Light == spawned));
                _lastWorkspaceSelection = spawned;
                StudioReflect.SelectInWorkspace(spawned);
                _status = $"Spawned Studio {kind} light.";
            }
            else
            {
                _status = $"Could not spawn {kind} light.";
            }
        }

        private void ApplyEnvPreset(string name, Color amb, float ambInt, bool fog, Color fogCol, float fogDens, float shadow)
        {
            _envAmbient = amb;
            _envAmbientIntensity = ambInt;
            _envFog = fog;
            _envFogColor = fogCol;
            _envFogDensity = fogDens;
            _envShadowDist = shadow;
            _lighting.ApplyEnvironment(amb, ambInt, fog, fogCol, fogDens, shadow);
            _status = $"Applied environment preset: {name}";
        }

        // ===================================================================== TAB 2: EXPRESSIONS & GESTURES

        private void DrawExpressionsTab()
        {
            var target = ActiveChar;
            if (target == null)
            {
                GUILayout.Label("Add and select a character in Studio first.");
                return;
            }

            var st = _expressions.GetOrCreateState(target.ObjectKey, target.Char);
            _expressions.GetPatternCounts(target.Char, out int maxBrow, out int maxEye, out int maxMouth);

            _scroll = GUILayout.BeginScrollView(_scroll);

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label($"Native Studio Expressions — {target.Name} (Persists in sequence until replaced):");

            bool faceChanged = false;
            faceChanged |= DrawIntStepper("Eyebrow Pattern", ref st.EyebrowPtn, 0, Mathf.Max(0, maxBrow - 1));
            faceChanged |= DrawIntStepper("Eyes Pattern", ref st.EyesPtn, 0, Mathf.Max(0, maxEye - 1));
            faceChanged |= DrawIntStepper("Mouth Pattern", ref st.MouthPtn, 0, Mathf.Max(0, maxMouth - 1));

            float nBrowOpen = DrawSliderRow("Eyebrow Open", st.EyebrowOpen, 0f, 1f);
            float nEyeOpen = DrawSliderRow("Eyes Open", st.EyesOpen, 0f, 1f);
            float nMouthOpen = DrawSliderRow("Mouth Open", st.MouthOpen, 0f, 1f);
            bool nBlink = GUILayout.Toggle(st.Blink, " Auto Blink");

            if (Mathf.Abs(nBrowOpen - st.EyebrowOpen) > 0.005f ||
                Mathf.Abs(nEyeOpen - st.EyesOpen) > 0.005f ||
                Mathf.Abs(nMouthOpen - st.MouthOpen) > 0.005f ||
                nBlink != st.Blink)
            {
                st.EyebrowOpen = nBrowOpen;
                st.EyesOpen = nEyeOpen;
                st.MouthOpen = nMouthOpen;
                st.Blink = nBlink;
                faceChanged = true;
            }

            if (faceChanged) _expressions.ApplyNativeFace(st);

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            _exprHoldMode = GUILayout.Toggle(_exprHoldMode, " Hold Duration (else Instant Apply)", GUILayout.Width(240));
            if (_exprHoldMode)
            {
                GUILayout.Label("Sec:", GUILayout.Width(32));
                _exprHoldSeconds = DrawFloatInput("expr_hold", _exprHoldSeconds, 45, 0f, 600f);
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("+ Queue Expression", GUILayout.Width(150)))
            {
                _floatBuffers.Remove("expr_hold");
                string extra = st.Overrides.Count > 0 ? $" +{st.Overrides.Count}bs" : "";
                var act = _expressions.SnapshotExpressionAction(
                    st,
                    $"Expr: Brow {st.EyebrowPtn} / Eye {st.EyesPtn} / Mouth {st.MouthPtn}{extra}",
                    _exprHoldMode ? DurationMode.CustomDuration : DurationMode.InstantApply,
                    _exprHoldMode ? _exprHoldSeconds : 0f);
                QueueOnActiveCharacter(act);
                _status = $"Queued {act.DisplayName} on {target.Name}.";
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(4);

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("Hand Gestures:");
            bool handChanged = false;
            handChanged |= DrawIntStepper("Left Hand", ref st.LeftHandPtn, 0, 30);
            handChanged |= DrawIntStepper("Right Hand", ref st.RightHandPtn, 0, 30);
            if (handChanged) _expressions.ApplyHandGestures(st);

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("+ Queue Gesture", GUILayout.Width(140)))
            {
                var act = _expressions.SnapshotGestureAction(
                    st,
                    $"Gesture: L{st.LeftHandPtn} / R{st.RightHandPtn}",
                    DurationMode.InstantApply,
                    0f);
                QueueOnActiveCharacter(act);
                _status = $"Queued {act.DisplayName} on {target.Name}.";
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(4);

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            _showBlendshapes = GUILayout.Toggle(_showBlendshapes, $" Granular Blendshape Sliders 0–200 ({st.CachedFaceMeshes.Count} meshes, {st.Overrides.Count} active overrides)");
            if (st.Overrides.Count > 0 && GUILayout.Button("Clear All", GUILayout.Width(76)))
            {
                _expressions.ClearOverrides(st);
                _status = "Cleared all blendshape overrides.";
            }
            if (_showBlendshapes)
            {
                GUILayout.Label("Filter:", GUILayout.Width(42));
                _bsSearch = GUILayout.TextField(_bsSearch ?? string.Empty, GUILayout.Width(150));
            }
            GUILayout.EndHorizontal();

            if (_showBlendshapes)
            {
                _bsScroll = GUILayout.BeginScrollView(_bsScroll, GUILayout.Height(200));
                foreach (var smr in st.CachedFaceMeshes)
                {
                    if (smr == null || smr.sharedMesh == null) continue;
                    var mesh = smr.sharedMesh;
                    for (int i = 0; i < mesh.blendShapeCount; i++)
                    {
                        string bsName = mesh.GetBlendShapeName(i);
                        if (!string.IsNullOrEmpty(_bsSearch) &&
                            bsName.IndexOf(_bsSearch, StringComparison.OrdinalIgnoreCase) < 0 &&
                            smr.name.IndexOf(_bsSearch, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;

                        string fullKey = smr.name + "::" + bsName;
                        bool hasOverride = st.Overrides.TryGetValue(fullKey, out float val);
                        if (!hasOverride) val = smr.GetBlendShapeWeight(i);

                        GUILayout.BeginHorizontal();
                        GUILayout.Label($"- {smr.name}.{bsName}", GUILayout.Width(270));
                        float nv = GUILayout.HorizontalSlider(val, 0f, 200f, GUILayout.ExpandWidth(true));
                        GUILayout.Label(nv.ToString("0", CultureInfo.InvariantCulture), GUILayout.Width(34));
                        if (Mathf.Abs(nv - val) > 0.1f)
                            st.Overrides[fullKey] = nv;
                        if (hasOverride && GUILayout.Button("Clr", GUILayout.Width(34)))
                            st.Overrides.Remove(fullKey);
                        GUILayout.EndHorizontal();
                    }
                }
                GUILayout.EndScrollView();
            }
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
        }

        // ===================================================================== TAB 3: POSES (PAGINATED)

        private void DrawPosesTab()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Poses ({_scanner.Poses.Count}):", GUILayout.Width(105));
            GUILayout.Label("Search:", GUILayout.Width(50));
            string nextSearch = GUILayout.TextField(_poseSearch ?? string.Empty);
            if (nextSearch != _poseSearch) { _poseSearch = nextSearch; _posePage = 0; }
            if (GUILayout.Button("Clear", GUILayout.Width(48))) { _poseSearch = string.Empty; _posePage = 0; }

            if (_scanner.PoseFolders.Count > 1)
            {
                if (_poseFolderIndex >= _scanner.PoseFolders.Count) _poseFolderIndex = 0;
                if (GUILayout.Button("<", GUILayout.Width(24))) { _poseFolderIndex = (_poseFolderIndex - 1 + _scanner.PoseFolders.Count) % _scanner.PoseFolders.Count; _posePage = 0; }
                GUILayout.Label("- " + _scanner.PoseFolders[_poseFolderIndex], GUILayout.Width(145));
                if (GUILayout.Button(">", GUILayout.Width(24))) { _poseFolderIndex = (_poseFolderIndex + 1) % _scanner.PoseFolders.Count; _posePage = 0; }
            }
            GUILayout.EndHorizontal();

            string selectedFolder = _poseFolderIndex > 0 && _poseFolderIndex < _scanner.PoseFolders.Count ? _scanner.PoseFolders[_poseFolderIndex] : null;
            var filtered = _scanner.Poses.Where(p =>
                (selectedFolder == null || string.Equals(p.Folder, selectedFolder, StringComparison.OrdinalIgnoreCase)) &&
                (Matches(_poseSearch, p.Name) || Matches(_poseSearch, p.Folder))).ToList();

            int totalPages = Mathf.Max(1, Mathf.CeilToInt(filtered.Count / (float)PageSize));
            if (_posePage >= totalPages) _posePage = totalPages - 1;

            GUILayout.BeginHorizontal(GUI.skin.box);
            _poseHoldUntilNext = GUILayout.Toggle(_poseHoldUntilNext, " Hold Until Next", GUILayout.Width(130));
            if (!_poseHoldUntilNext)
            {
                GUILayout.Label("Hold(s):", GUILayout.Width(50));
                _poseQueueDuration = DrawFloatInput("pose_hold", _poseQueueDuration, 44, 0f, 600f);
            }
            GUI.enabled = ActiveChar != null && _poses.CanUndo(ActiveChar.Char);
            if (GUILayout.Button("Undo Pose", GUILayout.Width(88)))
                _poses.UndoPose(ActiveChar.Char, out _status);
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            DrawPager(filtered.Count, ref _posePage, totalPages);
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll, GUI.skin.box);
            int start = _posePage * PageSize;
            int end = Mathf.Min(filtered.Count, start + PageSize);
            for (int i = start; i < end; i++)
            {
                var p = filtered[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label("- " + p.Folder, GUILayout.Width(185));
                GUILayout.Label(p.Name, GUILayout.ExpandWidth(true));
                if (GUILayout.Button("Apply", GUILayout.Width(60)))
                {
                    if (ActiveChar != null)
                        _poses.ApplyPose(ActiveChar.Char, p.FilePath, out _status);
                    else
                        _status = "Select a character first.";
                }
                if (GUILayout.Button("+ Queue", GUILayout.Width(72)))
                {
                    _floatBuffers.Remove("pose_hold");
                    QueueOnActiveCharacter(new SequenceAction
                    {
                        Type = ActionType.Pose,
                        DisplayName = $"Pose: {p.Name}",
                        DurationMode = _poseHoldUntilNext ? DurationMode.HoldUntilNext : DurationMode.CustomDuration,
                        DurationSeconds = _poseHoldUntilNext ? 3.0f : _poseQueueDuration,
                        PoseFilePath = p.FilePath
                    });
                    _status = $"Queued pose: {p.Name}";
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        // ===================================================================== TAB 4: ANIMATIONS (PAGINATED)

        private void DrawAnimationsTab()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Anims ({_scanner.Animations.Count}):", GUILayout.Width(105));
            GUILayout.Label("Search:", GUILayout.Width(50));
            string nextSearch = GUILayout.TextField(_animSearch ?? string.Empty);
            if (nextSearch != _animSearch) { _animSearch = nextSearch; _animPage = 0; }
            if (GUILayout.Button("Clear", GUILayout.Width(48))) { _animSearch = string.Empty; _animPage = 0; }

            if (_scanner.AnimationGroups.Count > 1)
            {
                if (_animGroupIndex >= _scanner.AnimationGroups.Count) _animGroupIndex = 0;
                if (GUILayout.Button("<", GUILayout.Width(24))) { _animGroupIndex = (_animGroupIndex - 1 + _scanner.AnimationGroups.Count) % _scanner.AnimationGroups.Count; _animPage = 0; }
                GUILayout.Label(_scanner.AnimationGroups[_animGroupIndex], GUILayout.Width(120));
                if (GUILayout.Button(">", GUILayout.Width(24))) { _animGroupIndex = (_animGroupIndex + 1) % _scanner.AnimationGroups.Count; _animPage = 0; }
            }
            GUILayout.EndHorizontal();

            string selectedGroup = _animGroupIndex > 0 && _animGroupIndex < _scanner.AnimationGroups.Count ? _scanner.AnimationGroups[_animGroupIndex] : null;
            var filtered = _scanner.Animations.Where(a =>
                (selectedGroup == null || string.Equals(a.GroupName, selectedGroup, StringComparison.Ordinal)) &&
                (Matches(_animSearch, a.Name) || Matches(_animSearch, a.CategoryName) || Matches(_animSearch, a.GroupName) || Matches(_animSearch, a.Source))).ToList();

            int totalPages = Mathf.Max(1, Mathf.CeilToInt(filtered.Count / (float)PageSize));
            if (_animPage >= totalPages) _animPage = totalPages - 1;

            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label("Spd:", GUILayout.Width(32));
            float newSpd = GUILayout.HorizontalSlider(_animPreviewSpeed, 0.1f, 3.0f, GUILayout.Width(85));
            GUILayout.Label(_animPreviewSpeed.ToString("0.0", CultureInfo.InvariantCulture) + "x", GUILayout.Width(34));
            if (Mathf.Abs(newSpd - _animPreviewSpeed) > 0.005f)
            {
                _animPreviewSpeed = newSpd;
                if (ActiveChar != null) _animations.SetSpeed(ActiveChar.Char, _animPreviewSpeed);
            }

            bool newLoop = GUILayout.Toggle(_animPreviewLoop, " Loop", GUILayout.Width(54));
            if (newLoop != _animPreviewLoop)
            {
                _animPreviewLoop = newLoop;
                if (ActiveChar != null) _animations.SetForceLoop(ActiveChar.Char, _animPreviewLoop);
            }

            if (GUILayout.Button("Restart", GUILayout.Width(58)) && ActiveChar != null)
                _animations.Restart(ActiveChar.Char);

            if (AnimationLengthCache.Measuring)
                GUILayout.Label($"- {AnimationLengthCache.Done}/{AnimationLengthCache.Total}", GUILayout.Width(85));
            else if (GUILayout.Button("Measure All", GUILayout.Width(86)))
            {
                Plugin.Instance.StartCoroutine(AnimationLengthCache.MeasureAll(_scanner.Animations));
                _status = "Measuring animation clip lengths in background...";
            }

            GUILayout.FlexibleSpace();
            DrawPager(filtered.Count, ref _animPage, totalPages);
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll, GUI.skin.box);
            int start = _animPage * PageSize;
            int end = Mathf.Min(filtered.Count, start + PageSize);
            for (int i = start; i < end; i++)
            {
                var a = filtered[i];
                var measure = AnimationLengthCache.Get(a.StableKey);
                string durText = measure != null ? measure.Display : "auto";

                GUILayout.BeginHorizontal();
                GUILayout.Label(a.GroupName, GUILayout.Width(90));
                GUILayout.Label(a.CategoryName, GUILayout.Width(110));
                GUILayout.Label(a.Name, GUILayout.ExpandWidth(true));
                GUILayout.Label("- " + a.Source, GUILayout.Width(125));
                GUILayout.Label("- " + durText, GUILayout.Width(52));

                if (GUILayout.Button("Play", GUILayout.Width(48)))
                {
                    if (ActiveChar != null)
                        _animations.PlayAnimation(ActiveChar.Char, a, _animPreviewSpeed, _animPreviewLoop, out _, out _status);
                    else
                        _status = "Select a character first.";
                }
                if (GUILayout.Button("+ Queue", GUILayout.Width(66)))
                {
                    QueueOnActiveCharacter(new SequenceAction
                    {
                        Type = ActionType.Animation,
                        DisplayName = $"Anim: {a.Name}",
                        DurationMode = DurationMode.AutoFromAnimation,
                        DurationSeconds = measure != null && !measure.IsPose ? measure.Length : 3.0f,
                        AnimationKey = a.StableKey,
                        AnimGroup = a.Group,
                        AnimCategory = a.Category,
                        AnimNo = a.No,
                        AnimSpeed = _animPreviewSpeed,
                        AnimForceLoop = _animPreviewLoop
                    });
                    _status = $"Queued animation: {a.Name} ({durText})";
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        // ===================================================================== TAB 5: SEQUENCE BUILDER + TIMELINE BAKE

        private void DrawSequenceTab()
        {
            float totalDur = _player.RecalculateTotalDuration();

            // 1. Project & Preset Bar
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label("Sequence:", GUILayout.Width(68));
            Project.Name = GUILayout.TextField(Project.Name ?? string.Empty, GUILayout.Width(205));

            if (GUILayout.Button("Save .json", GUILayout.Width(76)))
            {
                _floatBuffers.Clear();
                SequenceStorage.SavePresetFile(Project, out _, out _status);
                _presetFiles = SequenceStorage.ListPresetFiles();
            }
            if (GUILayout.Button(_showPresetsPanel ? "Hide Presets" : $"Presets ({_presetFiles.Count})", GUILayout.Width(98)))
            {
                _showPresetsPanel = !_showPresetsPanel;
                if (_showPresetsPanel) _presetFiles = SequenceStorage.ListPresetFiles();
            }
            if (GUILayout.Button("Auto-Bind", GUILayout.Width(78)))
            {
                _scanner.RefreshSceneObjects();
                int spawned = SequenceStorage.AutoBindToScene(Project, _scanner, _lighting, spawnMissingLights: true);
                _status = spawned > 0
                    ? $"Re-bound scene and spawned {spawned} missing light(s)."
                    : "Re-bound character lanes and lights to current Studio scene.";
            }
            if (GUILayout.Button("New", GUILayout.Width(44)))
            {
                _floatBuffers.Clear();
                _lighting.ResetToStudioDefaultEnvironment();
                Plugin.LoadProject(new SequenceProject(), false, "Started new sequence & reset environment.");
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Saved Presets Drawer (Load OR + Append to chain sequences)
            if (_showPresetsPanel)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label($"Saved Presets ({_presetFiles.Count}) — Use 'Load' to replace or '+ Append' to chain after the current sequence:");
                if (_presetFiles.Count == 0)
                {
                    GUILayout.Label("No saved .json presets yet. Click 'Save .json' above to save the current sequence.");
                }
                else
                {
                    for (int i = 0; i < _presetFiles.Count; i++)
                    {
                        string path = _presetFiles[i];
                        string fileName = Path.GetFileName(path);
                        GUILayout.BeginHorizontal();
                        GUILayout.Label("- " + fileName, GUILayout.ExpandWidth(true));
                        if (GUILayout.Button("Load", GUILayout.Width(54)))
                        {
                            var loaded = SequenceStorage.LoadPresetFile(path, out string msg);
                            if (loaded != null)
                            {
                                _floatBuffers.Clear();
                                _lighting.ResetToStudioDefaultEnvironment();
                                Plugin.LoadProject(loaded, true, msg);
                                _showPresetsPanel = false;
                            }
                            else _status = msg;
                        }
                        if (GUILayout.Button("+ Append", GUILayout.Width(76)))
                        {
                            var incoming = SequenceStorage.LoadPresetFile(path, out string msg);
                            if (incoming != null)
                            {
                                _floatBuffers.Clear();
                                Plugin.AppendProject(incoming, Path.GetFileNameWithoutExtension(fileName));
                                _showPresetsPanel = false;
                            }
                            else _status = msg;
                        }
                        if (GUILayout.Button("Del", GUILayout.Width(38)))
                        {
                            SequenceStorage.DeletePresetFile(path, out _status);
                            _presetFiles = SequenceStorage.ListPresetFiles();
                            break;
                        }
                        GUILayout.EndHorizontal();
                    }
                }
                GUILayout.EndVertical();
            }

            // 2. Phase 4 — Timeline 1.5.6 Bake & VideoExport Bar
            GUILayout.BeginHorizontal(GUI.skin.box);
            bool tlReady = TimelineBridge.IsAvailable;
            string curSig = _player.ComputeBakeSignature();
            bool isDirty = TimelineBridge.HasBakedTrack && !string.Equals(curSig, TimelineBridge.LastBakedSignature, StringComparison.Ordinal);

            GUI.enabled = tlReady && !Project.IsEmpty() && totalDur > 0.05f;
            string bakeLabel = isDirty ? "Re-bake to Timeline" : "Bake to Timeline 1.5.6";
            if (GUILayout.Button(bakeLabel, GUILayout.Width(165), GUILayout.Height(24)))
            {
                _floatBuffers.Clear();
                TimelineBridge.BakeToTimeline(Project, _player, out _status);
            }
            GUI.enabled = tlReady;
            if (GUILayout.Button("Open Timeline", GUILayout.Width(104), GUILayout.Height(24)))
            {
                TimelineBridge.ToggleTimelineWindow(out _status);
            }
            GUI.enabled = tlReady && TimelineBridge.HasBakedTrack;
            if (GUILayout.Button("Unbake", GUILayout.Width(64), GUILayout.Height(24)))
            {
                TimelineBridge.RemoveFromTimeline(out _status);
            }
            GUI.enabled = true;

            GUILayout.Space(8);
            string bakeState = !tlReady
                ? "Timeline 1.5.6 not detected"
                : !TimelineBridge.HasBakedTrack
                    ? "Not baked yet (1 track -> VideoExport MP4/GIF)"
                    : isDirty
                        ? "Sequence edited — click Re-bake to update Timeline"
                        : $"Baked: 0.0s -> {TimelineBridge.LastBakedDuration.ToString("0.0", CultureInfo.InvariantCulture)}s (Ready for VideoExport)";
            GUILayout.Label("- " + bakeState, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            // 3. Playback Transport & Scrub Bar
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (!_player.IsPlaying)
            {
                if (GUILayout.Button("▶ Play", GUILayout.Width(72), GUILayout.Height(24)))
                {
                    _floatBuffers.Clear();
                    _player.Play();
                    _status = "Playing sequence...";
                }
            }
            else
            {
                if (GUILayout.Button("❚❚ Pause", GUILayout.Width(76), GUILayout.Height(24)))
                {
                    _player.Pause();
                    _status = "Paused sequence.";
                }
            }

            if (GUILayout.Button("■ Stop", GUILayout.Width(64), GUILayout.Height(24)))
            {
                if (_player.IsDrivenByTimeline)
                    TimelineBridge.StopTimeline();
                _player.Stop();
                SyncEnvironmentFromScene();
                _status = "Stopped sequence & restored pre-play lighting/fog.";
            }

            Project.Loop = GUILayout.Toggle(Project.Loop, " Loop", GUILayout.Width(58));

            GUILayout.Space(8);
            GUILayout.Label("Speed:", GUILayout.Width(46));
            Project.PlaybackSpeed = GUILayout.HorizontalSlider(Project.PlaybackSpeed, 0.2f, 3.0f, GUILayout.Width(100));
            GUILayout.Label(Project.PlaybackSpeed.ToString("0.00", CultureInfo.InvariantCulture) + "x", GUILayout.Width(42));
            if (GUILayout.Button("1x", GUILayout.Width(28))) Project.PlaybackSpeed = 1.0f;

            GUI.enabled = Mathf.Abs(Project.PlaybackSpeed - 1.0f) > 0.005f && !Project.IsEmpty();
            if (GUILayout.Button("Lock", GUILayout.Width(42)))
            {
                _floatBuffers.Clear();
                float locked = SequenceStorage.BakeSpeedIntoActions(Project);
                _player.RecalculateTotalDuration();
                _status = $"Locked {locked.ToString("0.##", CultureInfo.InvariantCulture)}x into current actions (master speed reset to 1.00x).";
            }
            GUI.enabled = true;

            GUILayout.FlexibleSpace();
            GUILayout.Label($"- {_player.CurrentTime.ToString("0.0", CultureInfo.InvariantCulture)}s / {totalDur.ToString("0.0", CultureInfo.InvariantCulture)}s", GUILayout.Width(115));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Scrub:", GUILayout.Width(46));
            float maxScrub = Mathf.Max(0.1f, totalDur);
            float scrubbed = GUILayout.HorizontalSlider(_player.CurrentTime, 0f, maxScrub, GUILayout.ExpandWidth(true));
            if (Mathf.Abs(scrubbed - _player.CurrentTime) > 0.02f && GUIUtility.hotControl != 0)
            {
                _player.Scrub(scrubbed);
                SyncEnvironmentFromScene();
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_player.LastTransitionNote))
                GUILayout.Label("- Engine: " + _player.LastTransitionNote);
            GUILayout.EndVertical();

            GUILayout.Space(4);

            // 4. Ordered Action Lanes
            _scroll = GUILayout.BeginScrollView(_scroll, GUI.skin.box);

            DrawLaneBlock(Project.LightingLane, isCharacterLane: false);
            DrawLaneBlock(Project.EnvironmentLane, isCharacterLane: false);

            if (Project.IsEmpty())
            {
                GUILayout.Label("No actions queued yet.");
                GUILayout.Label("Queue Lights/Environment (Tab 1), Expressions/Gestures (Tab 2), Poses (Tab 3), or Animations (Tab 4), or Load/+ Append Presets above.");
            }
            else
            {
                for (int c = 0; c < Project.CharacterLanes.Count; c++)
                {
                    if (DrawLaneBlock(Project.CharacterLanes[c], isCharacterLane: true))
                    {
                        Project.CharacterLanes.RemoveAt(c);
                        break;
                    }
                }
            }

            GUILayout.EndScrollView();
        }

        private bool DrawLaneBlock(ActionLane lane, bool isCharacterLane)
        {
            if (lane == null || lane.Actions.Count == 0) return false;

            var spans = _player.ResolveLane(lane);
            var runtime = _player.GetLaneState(lane.LaneId);
            float laneDur = spans.Count > 0 ? spans[spans.Count - 1].End : 0f;
            bool removeLane = false;

            GUILayout.BeginVertical(GUI.skin.box);

            GUILayout.BeginHorizontal();
            string headerTag = isCharacterLane ? "CHAR LANE" : "GLOBAL";
            GUILayout.Label($"- [{headerTag}] {lane.Name}  ({lane.Actions.Count} actions, {laneDur.ToString("0.0", CultureInfo.InvariantCulture)}s)", GUILayout.ExpandWidth(true));

            if (GUILayout.Button("+ Wait", GUILayout.Width(54)))
            {
                lane.Actions.Add(new SequenceAction
                {
                    Type = ActionType.Wait,
                    DisplayName = "Wait (Manual Spacer)",
                    DurationMode = DurationMode.CustomDuration,
                    DurationSeconds = 2.0f
                });
                _player.RecalculateTotalDuration();
            }

            if (isCharacterLane && _scanner.Characters.Count > 1)
            {
                if (GUILayout.Button("Swap Char", GUILayout.Width(76)))
                {
                    int curIdx = _scanner.Characters.FindIndex(c => c.ObjectKey == lane.TargetObjectKey);
                    int nextIdx = (curIdx + 1) % _scanner.Characters.Count;
                    lane.TargetObjectKey = _scanner.Characters[nextIdx].ObjectKey;
                    lane.Name = _scanner.Characters[nextIdx].Name;
                    _status = $"Reassigned lane to {lane.Name}.";
                }
            }

            if (GUILayout.Button("Clear", GUILayout.Width(52)))
            {
                lane.Actions.Clear();
                _floatBuffers.Clear();
                if (ReferenceEquals(lane, Project.EnvironmentLane))
                {
                    _lighting.ResetToStudioDefaultEnvironment();
                    SyncEnvironmentFromScene();
                }
                if (isCharacterLane) removeLane = true;
                _player.RecalculateTotalDuration();
            }
            GUILayout.EndHorizontal();

            if (isCharacterLane && runtime != null && (_player.IsPlaying || _player.IsPaused || _player.IsDrivenByTimeline))
            {
                GUILayout.Label($"- Active State  |  Body: {runtime.ActiveBodyLabel}  |  Expr: {runtime.ActiveExpressionLabel}  |  Hands: {runtime.ActiveGestureLabel}");
            }

            for (int i = 0; i < lane.Actions.Count; i++)
            {
                var act = lane.Actions[i];
                if (string.IsNullOrEmpty(act.Id))
                    act.Id = Guid.NewGuid().ToString("N");
                string rowKey = (lane.LaneId ?? "lane") + "_" + act.Id;

                var sp = i < spans.Count ? spans[i] : null;
                bool isCurrent = runtime != null && runtime.ActiveActionIndex == i && (_player.IsPlaying || _player.IsPaused || _player.IsDrivenByTimeline);
                string marker = isCurrent ? "▶" : $"{i + 1}.";

                GUILayout.BeginHorizontal();
                GUILayout.Label($"- {marker} [{act.Type}] {act.DisplayName}", GUILayout.ExpandWidth(true));

                if (act.Type == ActionType.Wait)
                {
                    GUILayout.Label("- Wait", GUILayout.Width(74));
                    float prevWait = act.DurationSeconds;
                    float nextWait = DrawFloatInput("dur_" + rowKey, prevWait, 42, 0f, 3600f);
                    act.DurationSeconds = nextWait;
                    if (Mathf.Abs(nextWait - prevWait) > 0.0001f)
                        _player.RecalculateTotalDuration();
                    GUILayout.Label("s", GUILayout.Width(12));
                }
                else
                {
                    string modeLabel = FormatDurationMode(act.DurationMode);
                    if (GUILayout.Button(modeLabel, GUILayout.Width(74)))
                    {
                        act.DurationMode = NextDurationMode(act.Type, act.DurationMode);
                        _floatBuffers.Remove("dur_" + rowKey);
                        _player.RecalculateTotalDuration();
                    }

                    if (act.DurationMode == DurationMode.CustomDuration ||
                        (act.DurationMode == DurationMode.HoldUntilNext && i < lane.Actions.Count - 1))
                    {
                        float prevDur = act.DurationSeconds;
                        float nextDur = DrawFloatInput("dur_" + rowKey, prevDur, 42, 0f, 3600f);
                        act.DurationSeconds = nextDur;
                        if (Mathf.Abs(nextDur - prevDur) > 0.0001f)
                            _player.RecalculateTotalDuration();
                        GUILayout.Label("s", GUILayout.Width(12));
                    }
                    else if (act.DurationMode == DurationMode.AutoFromAnimation && sp != null)
                    {
                        GUILayout.Label($"- {sp.Duration.ToString("0.0", CultureInfo.InvariantCulture)}s", GUILayout.Width(58));
                    }
                    else
                    {
                        GUILayout.Label(act.DurationMode == DurationMode.InstantApply ? "- 0s" : "- hold", GUILayout.Width(58));
                    }
                }

                if (act.Type == ActionType.Animation)
                {
                    float prevSpd = act.AnimSpeed;
                    float nextSpd = DrawFloatInput("spd_" + rowKey, prevSpd, 34, 0.1f, 10.0f);
                    act.AnimSpeed = nextSpd;
                    if (Mathf.Abs(nextSpd - prevSpd) > 0.0001f)
                        _player.RecalculateTotalDuration();
                    GUILayout.Label("x", GUILayout.Width(12));
                }

                if (GUILayout.Button("Up", GUILayout.Width(32)) && i > 0) Swap(lane.Actions, i, i - 1);
                if (GUILayout.Button("Dn", GUILayout.Width(32)) && i < lane.Actions.Count - 1) Swap(lane.Actions, i, i + 1);
                if (GUILayout.Button("Dup", GUILayout.Width(36)))
                {
                    lane.Actions.Insert(i + 1, SequenceStorage.CloneAction(act));
                    _player.RecalculateTotalDuration();
                    break;
                }
                if (GUILayout.Button("Del", GUILayout.Width(34)))
                {
                    _floatBuffers.Remove("dur_" + rowKey);
                    _floatBuffers.Remove("spd_" + rowKey);
                    lane.Actions.RemoveAt(i);
                    _player.RecalculateTotalDuration();
                    break;
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
            GUILayout.Space(4);
            return removeLane;
        }

        private static string FormatDurationMode(DurationMode mode)
        {
            switch (mode)
            {
                case DurationMode.AutoFromAnimation: return "Auto";
                case DurationMode.InstantApply: return "Instant";
                case DurationMode.HoldUntilNext: return "Hold";
                default: return "Custom";
            }
        }

        private static DurationMode NextDurationMode(ActionType type, DurationMode current)
        {
            switch (type)
            {
                case ActionType.Animation:
                    return current == DurationMode.AutoFromAnimation ? DurationMode.CustomDuration : DurationMode.AutoFromAnimation;
                case ActionType.Pose:
                    return current == DurationMode.HoldUntilNext ? DurationMode.CustomDuration : DurationMode.HoldUntilNext;
                default:
                    return current == DurationMode.InstantApply ? DurationMode.CustomDuration : DurationMode.InstantApply;
            }
        }

        // ===================================================================== UI HELPERS

        private static void DrawPager(int totalCount, ref int page, int totalPages)
        {
            if (GUILayout.Button("< Prev", GUILayout.Width(54)) && page > 0) page--;
            GUILayout.Label($"- {page + 1}/{totalPages} ({totalCount})", GUILayout.Width(96));
            if (GUILayout.Button("Next >", GUILayout.Width(54)) && page < totalPages - 1) page++;
        }

        private static bool Matches(string query, string text)
        {
            return string.IsNullOrEmpty(query) ||
                   (!string.IsNullOrEmpty(text) && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static float DrawSliderRow(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(115));
            float nv = GUILayout.HorizontalSlider(value, min, max, GUILayout.ExpandWidth(true));
            GUILayout.Label(nv.ToString("0.00", CultureInfo.InvariantCulture), GUILayout.Width(48));
            GUILayout.EndHorizontal();
            return nv;
        }

        private static bool DrawIntStepper(string label, ref int value, int min, int max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(125));
            int before = value;
            if (GUILayout.Button("-", GUILayout.Width(28))) value = Mathf.Max(min, value - 1);
            GUILayout.Label(value.ToString(CultureInfo.InvariantCulture), GUILayout.Width(36));
            if (GUILayout.Button("+", GUILayout.Width(28))) value = Mathf.Min(max, value + 1);
            value = Mathf.RoundToInt(GUILayout.HorizontalSlider(value, min, max, GUILayout.ExpandWidth(true)));
            GUILayout.EndHorizontal();
            return value != before;
        }

        private float DrawFloatInput(string key, float value, float width, float min = 0f, float max = 9999f)
        {
            if (!_floatBuffers.TryGetValue(key, out var buf))
            {
                buf = new FloatBuffer
                {
                    Text = value.ToString("0.##", CultureInfo.InvariantCulture),
                    LastValue = value
                };
                _floatBuffers[key] = buf;
            }
            else if (Mathf.Abs(value - buf.LastValue) > 0.0001f)
            {
                buf.Text = value.ToString("0.##", CultureInfo.InvariantCulture);
                buf.LastValue = value;
            }

            string next = GUILayout.TextField(buf.Text, GUILayout.Width(width));
            if (!string.Equals(next, buf.Text, StringComparison.Ordinal))
            {
                string sanitized = SanitizeFloatText(next);
                buf.Text = sanitized;

                if (float.TryParse(sanitized, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                {
                    float clamped = Mathf.Clamp(parsed, min, max);
                    buf.LastValue = clamped;
                    return clamped;
                }
            }

            return value;
        }

        private static string SanitizeFloatText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var sb = new StringBuilder(raw.Length);
            bool seenDot = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c >= '0' && c <= '9')
                {
                    sb.Append(c);
                }
                else if ((c == '.' || c == ',') && !seenDot)
                {
                    sb.Append('.');
                    seenDot = true;
                }
            }
            return sb.ToString();
        }

        private void QueueOnActiveCharacter(SequenceAction action)
        {
            var target = ActiveChar;
            if (target == null) return;
            var lane = Project.CharacterLanes.FirstOrDefault(l => l.TargetObjectKey == target.ObjectKey);
            if (lane == null)
            {
                lane = new ActionLane { Name = target.Name, TargetObjectKey = target.ObjectKey };
                Project.CharacterLanes.Add(lane);
            }
            lane.Actions.Add(action);
            _player.RecalculateTotalDuration();
        }

        private static void Swap<T>(List<T> list, int a, int b)
        {
            T tmp = list[a];
            list[a] = list[b];
            list[b] = tmp;
        }
    }
}