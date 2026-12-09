using System;
using System.Collections.Generic;
using Fifini.Core.Cloth;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Fifini.Core.Time;
using Fifini.Runtime.Replay;
using UnityEngine;
using UnityEngine.UIElements;
using QualityLevel = Fifini.Core.Settings.QualityLevel;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.UI
{
    /// <summary>
    /// Binds the UI Toolkit panel (Assets/_Project/UI/FifiniPanel.uxml) to <see cref="SimSettings"/> through the
    /// <see cref="SimulationHost"/>: wind, material &amp; physics, set piece, rendering and time controls write the
    /// settings when the user moves them, and are refreshed from the settings every frame (so keyboard shortcuts and
    /// other systems stay in sync). Also drives the replay timeline (<see cref="ReplayController"/>) and the HUD.
    ///
    /// Shortcuts: Tab panel · H HUD · Space pause · N step · T replay · , / . previous/next marker ·
    /// [ / ] slower/faster (replay speed while replaying).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    [DisallowMultipleComponent]
    public sealed class FifiniUIController : MonoBehaviour
    {
        static readonly string[] ClothSlots = { "Flag", "Net", "Shirt" };
        static readonly string[] ClothPresetNames = { "Nylon flag", "Goal net", "Cotton shirt", "Wet shirt" };
        static readonly string[] SetPieceNames = { "Corner", "Penalty", "Free kick" };
        static readonly string[] FocusNames = { "Full view", "Flag", "Net", "Player", "Ball", "Grass" };
        static readonly string[] QualityNames = { "Low", "High" };
        static readonly float[] ReplaySpeeds = { 0.1f, 0.25f, 0.5f, 1f };
        static readonly string[] ReplaySpeedNames = { "0.1x", "0.25x", "0.5x", "1x" };
        static readonly float[] TimeScaleSteps = { 0.1f, 0.25f, 0.5f, 0.75f, 1f };

        static readonly (DebugOverlay flag, string name, string label)[] OverlayToggles =
        {
            (DebugOverlay.Wireframe, "overlay-wireframe", "Wireframe"),
            (DebugOverlay.Springs, "overlay-springs", "Springs"),
            (DebugOverlay.PinnedParticles, "overlay-pins", "Pinned particles"),
            (DebugOverlay.Normals, "overlay-normals", "Normals"),
            (DebugOverlay.WindVectors, "overlay-wind", "Wind vectors"),
            (DebugOverlay.BallForces, "overlay-forces", "Ball forces"),
            (DebugOverlay.Trajectory, "overlay-trajectory", "Trajectory"),
            (DebugOverlay.SolverTrials, "overlay-solver", "Solver trials"),
            (DebugOverlay.Colliders, "overlay-colliders", "Colliders"),
            (DebugOverlay.Skeleton, "overlay-skeleton", "Skeleton"),
        };

        static readonly (ShadingMode mode, string name)[] ShadingButtons =
        {
            (ShadingMode.Flat, "shading-flat"),
            (ShadingMode.Gouraud, "shading-gouraud"),
            (ShadingMode.Phong, "shading-phong"),
            (ShadingMode.Pbr, "shading-pbr"),
        };

        [Tooltip("Seconds between HUD text updates.")]
        [SerializeField] float hudInterval = 0.25f;
        [SerializeField] bool keyboardShortcuts = true;
        [SerializeField] bool startWithPanelOpen = true;

        UIDocument _document;
        VisualElement _root, _panel, _hud, _timeline;
        readonly List<Action> _refreshers = new List<Action>();
        int _clothSlot = 1;   // Net

        // HUD
        Label _hudFps, _hudSim, _hudCounts, _hudMode;
        float _smoothedDt = 1f / 60f;
        float _nextHud;
        readonly HudStatsCollector _stats = new HudStatsCollector();

        // Timeline
        Button _tlLive, _tlReplay, _tlPlay;
        VisualElement _tlTrack, _tlFill, _tlHandle, _tlMarkers;
        Label _tlTime;
        DropdownField _tlSpeed;
        int _markerVersion = -1;
        int _markerCount = -1;
        float _markerOldest = float.NaN;
        bool _scrubbing;

        // Rendering
        DropdownField _camera;
        readonly CameraSelectorProbe _cameras = new CameraSelectorProbe();
        Button _placeButton, _targetButton, _kickButton;

        SimulationHost Host => SimulationHost.Instance;
        SimSettings Settings => Host != null ? Host.Settings : null;
        ReplayController Replay => ReplayController.Instance;

        void OnEnable()
        {
            _document = GetComponent<UIDocument>();
            Bind();
        }

        void OnDisable()
        {
            _refreshers.Clear();
            _root = null;
        }

        void Update()
        {
            // The UIDocument rebuilds its tree when re-enabled or live-reloaded: bind again to the new one.
            if (_document != null && _document.rootVisualElement != _root) Bind();
            if (_root == null) return;

            if (keyboardShortcuts) HandleShortcuts();

            if (_cameras.Refresh()) PopulateCameras();

            var s = Settings;
            if (s != null && _panel != null && _panel.resolvedStyle.display != DisplayStyle.None)
                foreach (var refresh in _refreshers) refresh();

            UpdateTimeline();
            UpdateHud();
        }

        // ======================================================================================================
        // Binding

        void Bind()
        {
            _refreshers.Clear();
            _root = _document != null ? _document.rootVisualElement : null;
            if (_root == null) return;

            _panel = _root.Q<VisualElement>("panel");
            _hud = _root.Q<VisualElement>("hud");
            _timeline = _root.Q<VisualElement>("timeline");
            if (_panel != null) _panel.style.display = startWithPanelOpen ? DisplayStyle.Flex : DisplayStyle.None;

            BindWind();
            BindMaterials();
            BindSetPiece();
            BindRendering();
            BindTime();
            BindTimeline();
            BindHud();
        }

        void BindWind()
        {
            BindSlider("wind-speed", "Speed", 0f, 25f, s => s.Wind.Speed, (s, v) => s.Wind.Speed = v, v => $"{v:F1} m/s");
            BindSlider("wind-turbulence", "Turbulence", 0f, 1f, s => s.Wind.Turbulence, (s, v) => s.Wind.Turbulence = v, v => $"{v:F2}");
            BindSlider("wind-gust-scale", "Gust size", 0.02f, 0.3f, s => s.Wind.NoiseScale, (s, v) => s.Wind.NoiseScale = v,
                       v => $"{1f / Mathf.Max(0.001f, v):F0} m");

            var host = _root.Q<VisualElement>("wind-dial-host");
            var label = _root.Q<Label>("wind-direction-label");
            if (host == null) return;
            host.Clear();
            var dial = new DirectionDial();
            host.Add(dial);
            dial.Changed += deg =>
            {
                var s = Settings;
                if (s != null) s.Wind.DirectionDegrees = deg;
            };
            _refreshers.Add(() =>
            {
                float deg = Settings.Wind.DirectionDegrees;
                dial.SetValueWithoutNotify(deg);
                if (label != null) label.text = $"Direction\n{Mathf.Repeat(deg, 360f):F0}°";
            });
        }

        void BindMaterials()
        {
            var slot = BindDropdown("cloth-slot", "Cloth", ClothSlots, () => _clothSlot, i => _clothSlot = i);
            BindDropdown("cloth-preset", "Preset", ClothPresetNames, () => PresetIndex(CurrentCloth()), i =>
            {
                var s = Settings;
                if (s == null) return;
                SetCloth(s, CreatePreset(i));
            });
            BindSlider("cloth-stiffness", "Stiffness", 0f, 1f, s => CurrentCloth().StructuralStiffness,
                       (s, v) => CurrentCloth().StructuralStiffness = v, v => $"{v:F2}");
            BindSlider("cloth-bend", "Bending", 0f, 1f, s => CurrentCloth().BendStiffness,
                       (s, v) => CurrentCloth().BendStiffness = v, v => $"{v:F2}");
            BindSlider("cloth-damping", "Damping", 0f, 5f, s => CurrentCloth().Damping,
                       (s, v) => CurrentCloth().Damping = v, v => $"{v:F2} /s");
            BindSlider("physics-gravity", "Gravity", 0f, 20f, s => -s.Physics.Gravity.Y,
                       (s, v) => s.Physics.Gravity = new NVector3(s.Physics.Gravity.X, -v, s.Physics.Gravity.Z), v => $"{v:F2} m/s²");
            BindSlider("physics-drag", "Air drag", 0f, 3f, s => s.Physics.DragMultiplier,
                       (s, v) => s.Physics.DragMultiplier = v, v => $"{v:F2}×");
            if (slot != null) slot.tooltip = "Which cloth material the sliders below edit";
        }

        ClothSettings CurrentCloth()
        {
            var s = Settings;
            switch (_clothSlot)
            {
                case 0: return s.Flag;
                case 2: return s.Shirt;
                default: return s.Net;
            }
        }

        void SetCloth(SimSettings s, ClothSettings value)
        {
            switch (_clothSlot)
            {
                case 0: s.Flag = value; break;
                case 2: s.Shirt = value; break;
                default: s.Net = value; break;
            }
        }

        static ClothSettings CreatePreset(int index)
        {
            switch (index)
            {
                case 0: return ClothPresets.NylonFlag();
                case 2: return ClothPresets.CottonShirt();
                case 3: return ClothPresets.WetShirt();
                default: return ClothPresets.GoalNet();
            }
        }

        static int PresetIndex(ClothSettings c)
        {
            if (c == null) return -1;
            for (int i = 0; i < ClothPresetNames.Length; i++)
                if (string.Equals(c.Name, CreatePreset(i).Name, StringComparison.Ordinal)) return i;
            return -1;
        }

        void BindSetPiece()
        {
            BindDropdown("setpiece-type", "Type", SetPieceNames, () => (int)Settings.SetPiece.Type,
                         i => { var s = Settings; if (s != null) s.SetPiece.Type = (SetPieceType)i; });
            BindSlider("setpiece-power", "Power", 10f, 35f, s => s.SetPiece.Speed, (s, v) => s.SetPiece.Speed = v, v => $"{v:F1} m/s");
            BindSlider("setpiece-sidespin", "Side spin", -60f, 60f, s => s.SetPiece.SideSpin, (s, v) => s.SetPiece.SideSpin = v,
                       v => $"{v:F0} rad/s");
            BindSlider("setpiece-topspin", "Top spin", -20f, 20f, s => s.SetPiece.TopSpin, (s, v) => s.SetPiece.TopSpin = v,
                       v => $"{v:F0} rad/s");

            _placeButton = BindButton("setpiece-place", SetPieceUIHooks.RequestPlacement);
            _targetButton = BindButton("setpiece-target", SetPieceUIHooks.RequestTargetPick);
            _kickButton = BindButton("setpiece-kick", SetPieceUIHooks.RequestKick);
            _refreshers.Add(() =>
            {
                _placeButton?.SetEnabled(SetPieceUIHooks.HasPlacement);
                _targetButton?.SetEnabled(SetPieceUIHooks.HasTargetPick);
                _kickButton?.SetEnabled(SetPieceUIHooks.HasKick);
            });
        }

        void BindRendering()
        {
            foreach (var (mode, name) in ShadingButtons)
            {
                var m = mode;
                var button = BindButton(name, () => { var s = Settings; if (s != null) s.Shading = m; });
                if (button == null) continue;
                _refreshers.Add(() => button.EnableInClassList("seg--active", Settings.Shading == m));
            }

            foreach (var (flag, name, label) in OverlayToggles)
            {
                var f = flag;
                var toggle = _root.Q<Toggle>(name);
                if (toggle == null) continue;
                toggle.label = label;
                toggle.focusable = false;
                toggle.RegisterValueChangedCallback(e =>
                {
                    var s = Settings;
                    if (s == null) return;
                    s.Overlays = e.newValue ? s.Overlays | f : s.Overlays & ~f;
                });
                _refreshers.Add(() => toggle.SetValueWithoutNotify(Settings.Has(f)));
            }

            BindDropdown("render-focus", "Focus", FocusNames, () => (int)Settings.Focus,
                         i => { var s = Settings; if (s != null) s.Focus = (FocusTarget)i; });
            BindDropdown("render-quality", "Quality", QualityNames, () => (int)Settings.Quality,
                         i => { var s = Settings; if (s != null) s.Quality = (QualityLevel)i; });
            BindSlider("render-grass", "Grass density", 0f, 1200f, s => s.GrassDensity, (s, v) => s.GrassDensity = v,
                       v => $"{v:F0} /m²");

            _camera = _root.Q<DropdownField>("render-camera");
            if (_camera != null)
            {
                _camera.label = "Camera";
                _camera.choices = new List<string> { "(no camera rig)" };
                _camera.index = 0;
                _camera.SetEnabled(false);
                _camera.RegisterValueChangedCallback(e =>
                {
                    int i = _camera.index;
                    if (_cameras.Available && i >= 0 && i < _cameras.Count) _cameras.Activate(i);
                });
                _refreshers.Add(() =>
                {
                    if (!_cameras.Available) return;
                    int active = _cameras.ActiveIndex;
                    if (active >= 0 && active < _camera.choices.Count && _camera.index != active)
                        _camera.SetValueWithoutNotify(_camera.choices[active]);
                });
                if (_cameras.Available) PopulateCameras();
            }
        }

        void PopulateCameras()
        {
            if (_camera == null || !_cameras.Available) return;
            var names = _cameras.Names();
            if (names.Count == 0) return;
            _camera.choices = names;
            int active = Mathf.Clamp(_cameras.ActiveIndex, 0, names.Count - 1);
            _camera.SetValueWithoutNotify(names[active]);
            _camera.SetEnabled(true);
        }

        void BindTime()
        {
            BindSlider("time-scale", "Slow motion", 0.1f, 1f, s => s.TimeScale, (s, v) => s.TimeScale = v, v => $"{v:F2}×");
            var pause = _root.Q<Toggle>("time-pause");
            if (pause != null)
            {
                pause.label = "Pause";
                pause.focusable = false;
                pause.RegisterValueChangedCallback(e =>
                {
                    var s = Settings;
                    if (s != null && !InReplay) s.Paused = e.newValue;
                });
                _refreshers.Add(() =>
                {
                    pause.SetValueWithoutNotify(Settings.Paused);
                    pause.SetEnabled(!InReplay);
                });
            }
            BindButton("time-step", StepOnce);
        }

        void BindHud()
        {
            _hudFps = _root.Q<Label>("hud-fps");
            _hudSim = _root.Q<Label>("hud-sim");
            _hudCounts = _root.Q<Label>("hud-counts");
            _hudMode = _root.Q<Label>("hud-mode");
        }

        // ---------- generic binders ----------

        Slider BindSlider(string name, string title, float low, float high, Func<SimSettings, float> get,
                          Action<SimSettings, float> set, Func<float, string> format)
        {
            var slider = _root.Q<Slider>(name);
            if (slider == null) return null;
            slider.lowValue = low;
            slider.highValue = high;
            slider.focusable = false;
            float shown = float.NaN;   // value the label shows (relabel only when it changes)
            void Relabel(float v)
            {
                if (v == shown) return;
                shown = v;
                slider.label = $"{title}  <b>{format(v)}</b>";
            }
            slider.RegisterValueChangedCallback(e =>
            {
                var s = Settings;
                if (s == null) return;
                set(s, e.newValue);
                Relabel(e.newValue);
            });
            _refreshers.Add(() =>
            {
                float v = get(Settings);
                if (Mathf.Abs(slider.value - v) > 1e-5f) slider.SetValueWithoutNotify(v);
                Relabel(v);
            });
            slider.label = title;
            return slider;
        }

        DropdownField BindDropdown(string name, string title, string[] choices, Func<int> get, Action<int> set)
        {
            var dd = _root.Q<DropdownField>(name);
            if (dd == null) return null;
            dd.label = title;
            dd.choices = new List<string>(choices);
            dd.index = 0;
            dd.RegisterValueChangedCallback(e =>
            {
                int i = dd.choices.IndexOf(e.newValue);
                if (i >= 0) set(i);
            });
            _refreshers.Add(() =>
            {
                int i = get();
                if (i >= 0 && i < dd.choices.Count && dd.index != i) dd.SetValueWithoutNotify(dd.choices[i]);
            });
            return dd;
        }

        Button BindButton(string name, Action onClick)
        {
            var button = _root.Q<Button>(name);
            if (button == null) return null;
            button.focusable = false;   // Space must not re-trigger the last clicked button
            button.clicked += onClick;
            return button;
        }

        // ======================================================================================================
        // Time and replay

        bool InReplay => Replay != null && Replay.InReplay;

        void StepOnce()
        {
            if (InReplay)
            {
                Replay.Playback.StepFrames(Replay.Sources, 1);
                return;
            }
            var host = Host;
            if (host == null || host.Settings == null || host.Clock == null) return;
            host.Settings.Paused = true;
            host.Clock.StepOnce();
        }

        void BindTimeline()
        {
            _tlLive = BindButton("tl-live", () => { if (InReplay) Replay.ExitReplay(); });
            _tlReplay = BindButton("tl-replay", () => Replay?.EnterReplay());
            _tlPlay = BindButton("tl-play", TogglePlay);
            BindButton("tl-prev", () => { if (InReplay) Replay.Playback.JumpToPreviousMarker(Replay.Sources); });
            BindButton("tl-next", () => { if (InReplay) Replay.Playback.JumpToNextMarker(Replay.Sources); });
            BindButton("tl-step-back", () => { if (EnsureReplay(false)) Replay.Playback.StepFrames(Replay.Sources, -1); });
            BindButton("tl-step-fwd", () => { if (InReplay) Replay.Playback.StepFrames(Replay.Sources, 1); });

            _tlTrack = _root.Q<VisualElement>("tl-track");
            _tlFill = _root.Q<VisualElement>("tl-fill");
            _tlHandle = _root.Q<VisualElement>("tl-handle");
            _tlMarkers = _root.Q<VisualElement>("tl-markers");
            _tlTime = _root.Q<Label>("tl-time");
            _markerVersion = -1;
            _markerCount = -1;

            if (_tlTrack != null)
            {
                _tlTrack.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (!EnsureReplay(false)) return;
                    _scrubbing = true;
                    _tlTrack.CapturePointer(e.pointerId);
                    ScrubTo(e.localPosition.x);
                    e.StopPropagation();
                });
                _tlTrack.RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (!_scrubbing || !_tlTrack.HasPointerCapture(e.pointerId)) return;
                    ScrubTo(e.localPosition.x);
                });
                _tlTrack.RegisterCallback<PointerUpEvent>(e =>
                {
                    _scrubbing = false;
                    if (_tlTrack.HasPointerCapture(e.pointerId)) _tlTrack.ReleasePointer(e.pointerId);
                });
            }

            _tlSpeed = _root.Q<DropdownField>("tl-speed");
            if (_tlSpeed != null)
            {
                _tlSpeed.choices = new List<string>(ReplaySpeedNames);
                _tlSpeed.index = 2;
                _tlSpeed.RegisterValueChangedCallback(e =>
                {
                    int i = _tlSpeed.choices.IndexOf(e.newValue);
                    if (i >= 0 && Replay != null && Replay.Playback != null) Replay.Playback.Speed = ReplaySpeeds[i];
                });
            }
        }

        bool EnsureReplay(bool play)
        {
            if (Replay == null) return false;
            if (Replay.InReplay) return true;
            return Replay.EnterReplay(Replay.Recorder != null ? Replay.Recorder.NewestTime : (float?)null, play);
        }

        void TogglePlay()
        {
            if (Replay == null) return;
            if (!Replay.InReplay)
            {
                Replay.EnterReplay();
                return;
            }
            var pb = Replay.Playback;
            if (!pb.Playing && pb.Cursor >= Replay.Recorder.NewestTime - 1e-4f) pb.SeekTo(Replay.Sources, Replay.Recorder.OldestTime);
            pb.Playing = !pb.Playing;
        }

        void ScrubTo(float localX)
        {
            if (_tlTrack == null || !InReplay) return;
            float w = _tlTrack.contentRect.width;
            if (w <= 1f) return;
            Replay.Playback.Playing = false;
            Replay.Playback.SeekNormalized(Replay.Sources, Mathf.Clamp01(localX / w));
        }

        void UpdateTimeline()
        {
            if (_timeline == null) return;
            var replay = Replay;
            var rec = replay != null ? replay.Recorder : null;
            bool hasRecording = rec != null && !rec.IsEmpty;
            bool inReplay = InReplay;

            _timeline.EnableInClassList("timeline--replay", inReplay);
            _tlLive?.EnableInClassList("tl-live--on", !inReplay);
            _tlReplay?.SetEnabled(hasRecording && !inReplay);
            if (_tlPlay != null) _tlPlay.text = inReplay && replay.Playback.Playing ? "II" : ">";
            if (_tlSpeed != null && replay != null && replay.Playback != null)
            {
                int i = Array.IndexOf(ReplaySpeeds, replay.Playback.Speed);
                if (i >= 0 && _tlSpeed.index != i) _tlSpeed.SetValueWithoutNotify(_tlSpeed.choices[i]);
            }

            float normalized = 1f;
            if (inReplay) normalized = replay.Playback.Normalized;
            if (_tlFill != null) _tlFill.style.width = new Length(normalized * 100f, LengthUnit.Percent);
            if (_tlHandle != null)
            {
                _tlHandle.style.left = new Length(normalized * 100f, LengthUnit.Percent);
                _tlHandle.style.display = hasRecording ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (_tlTime != null)
            {
                if (!hasRecording) _tlTime.text = "no recording";
                else if (inReplay)
                    _tlTime.text = $"{replay.Playback.Cursor - rec.OldestTime:F2} / {rec.Duration:F2} s";
                else _tlTime.text = $"LIVE  ·  {rec.Duration:F1} s buffered";
            }

            if (hasRecording) UpdateMarkers(rec);
            else if (_markerCount != 0 && _tlMarkers != null) { _tlMarkers.Clear(); _markerCount = 0; }
        }

        void UpdateMarkers(ReplayRecorder rec)
        {
            if (_tlMarkers == null) return;
            // Positions are relative to the buffer, which slides while recording: rebuild when it changed.
            bool changed = rec.Markers.Count != _markerCount || rec.LayoutVersion != _markerVersion ||
                           !Mathf.Approximately(rec.OldestTime, _markerOldest);
            if (!changed) return;
            _markerCount = rec.Markers.Count;
            _markerVersion = rec.LayoutVersion;
            _markerOldest = rec.OldestTime;
            _tlMarkers.Clear();
            float duration = Mathf.Max(1e-4f, rec.Duration);
            foreach (var m in rec.Markers)
            {
                var tick = new VisualElement { pickingMode = PickingMode.Ignore };
                tick.AddToClassList("tl-marker");
                tick.AddToClassList("tl-marker--" + m.Kind.ToString().ToLowerInvariant());
                tick.style.left = new Length(Mathf.Clamp01((m.Time - rec.OldestTime) / duration) * 100f, LengthUnit.Percent);
                _tlMarkers.Add(tick);
            }
        }

        // ======================================================================================================
        // HUD

        void UpdateHud()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f) _smoothedDt = Mathf.Lerp(_smoothedDt, dt, 0.1f);
            if (_hud == null || _hud.resolvedStyle.display == DisplayStyle.None) return;
            if (Time.unscaledTime < _nextHud) return;
            _nextHud = Time.unscaledTime + Mathf.Max(0.05f, hudInterval);

            var host = Host;
            if (_hudFps != null) _hudFps.text = $"{1f / Mathf.Max(1e-4f, _smoothedDt):F0} fps  ·  {_smoothedDt * 1000f:F1} ms";
            if (host == null || host.Clock == null || host.Settings == null)
            {
                if (_hudSim != null) _hudSim.text = "no SimulationHost";
                return;
            }
            var clock = host.Clock;
            var s = host.Settings;
            string state = InReplay ? "REPLAY" : s.Paused ? "PAUSED" : s.TimeScale < 0.999f ? $"SLOW {s.TimeScale:F2}×" : "LIVE";
            if (_hudSim != null) _hudSim.text = $"t {clock.Time:F2} s  ·  step {clock.StepCount}  ·  {state}";

            var stats = _stats.Collect(host.Replayables);
            if (_hudCounts != null)
            {
                string blades = stats.Blades > 0 ? $"{stats.Blades:N0}" : "–";
                string text = $"particles {stats.Particles:N0}  ·  springs {stats.Springs:N0}  ·  blades {blades}";
                foreach (var extra in stats.Extra) text += $"\n{extra.Key} {extra.Value}";
                _hudCounts.text = text;
            }
            if (_hudMode != null) _hudMode.text = $"{ShadingName(s.Shading)}  ·  {FocusNames[Mathf.Clamp((int)s.Focus, 0, FocusNames.Length - 1)]}";
        }

        static string ShadingName(ShadingMode m)
        {
            switch (m)
            {
                case ShadingMode.Flat: return "FLAT";
                case ShadingMode.Gouraud: return "GOURAUD";
                case ShadingMode.Phong: return "PHONG";
                default: return "PBR";
            }
        }

        // ======================================================================================================
        // Shortcuts

        void HandleShortcuts()
        {
            if (UIInput.Pressed(UIKey.TogglePanel) && _panel != null)
                _panel.style.display = _panel.resolvedStyle.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;
            if (UIInput.Pressed(UIKey.ToggleHud) && _hud != null)
                _hud.style.display = _hud.resolvedStyle.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;

            var s = Settings;
            if (UIInput.Pressed(UIKey.ToggleReplay)) Replay?.ToggleReplay();

            if (InReplay)
            {
                var pb = Replay.Playback;
                if (UIInput.Pressed(UIKey.Pause)) TogglePlay();
                if (UIInput.Pressed(UIKey.StepFrame)) pb.StepFrames(Replay.Sources, 1);
                if (UIInput.Pressed(UIKey.PreviousMarker)) pb.JumpToPreviousMarker(Replay.Sources);
                if (UIInput.Pressed(UIKey.NextMarker)) pb.JumpToNextMarker(Replay.Sources);
                if (UIInput.Pressed(UIKey.Slower)) pb.Speed = StepSpeed(ReplaySpeeds, pb.Speed, -1);
                if (UIInput.Pressed(UIKey.Faster)) pb.Speed = StepSpeed(ReplaySpeeds, pb.Speed, +1);
                return;
            }

            if (s == null) return;
            if (UIInput.Pressed(UIKey.Pause)) s.Paused = !s.Paused;
            if (UIInput.Pressed(UIKey.StepFrame)) StepOnce();
            if (UIInput.Pressed(UIKey.Slower)) s.TimeScale = StepSpeed(TimeScaleSteps, s.TimeScale, -1);
            if (UIInput.Pressed(UIKey.Faster)) s.TimeScale = StepSpeed(TimeScaleSteps, s.TimeScale, +1);
        }

        /// <summary>The next value of <paramref name="steps"/> below (dir −1) or above (dir +1) <paramref name="current"/>.</summary>
        static float StepSpeed(float[] steps, float current, int dir)
        {
            if (dir > 0)
            {
                for (int i = 0; i < steps.Length; i++) if (steps[i] > current + 1e-4f) return steps[i];
                return steps[steps.Length - 1];
            }
            for (int i = steps.Length - 1; i >= 0; i--) if (steps[i] < current - 1e-4f) return steps[i];
            return steps[0];
        }
    }
}
