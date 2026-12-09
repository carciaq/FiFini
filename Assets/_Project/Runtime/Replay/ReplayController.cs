using System;
using System.Collections.Generic;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Time;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.Replay
{
    /// <summary>
    /// Records every <see cref="IReplayable"/> of the <see cref="SimulationHost"/> after each simulation step (every
    /// <see cref="recordEveryNSteps"/> steps) into a <see cref="ReplayRecorder"/>, and plays it back with a
    /// <see cref="ReplayPlayback"/>: while replaying, the simulation is paused through <c>SimSettings.Paused</c> and the
    /// systems are restored from the buffer each frame; leaving replay restores the newest frame and the previous pause
    /// state, so the live simulation continues exactly where it stopped.
    ///
    /// Markers are added automatically from the stage-A contract events of the systems the host knows about:
    /// <c>BallSimulator.Kicked</c> (kick), <c>BallSimulator.Bounced</c> (bounce) and <c>ClothSystem.Contact</c> with a
    /// sphere collider (net contact for a cloth whose replay id contains "net", "cloth contact" otherwise). Other
    /// systems can call <see cref="AddMarker"/>.
    /// </summary>
    [DefaultExecutionOrder(-900)]   // after SimulationHost (−1000)
    [DisallowMultipleComponent]
    public sealed class ReplayController : MonoBehaviour
    {
        [Tooltip("Seconds of simulation kept in the buffer.")]
        [SerializeField] float recordSeconds = 20f;
        [Tooltip("Record one frame every N simulation steps (2 at 120 Hz = 60 frames per second; playback blends frames).")]
        [SerializeField] [Range(1, 8)] int recordEveryNSteps = 2;
        [Tooltip("Markers of the same kind closer than this (s) are merged.")]
        [SerializeField] float markerMergeWindow = 0.3f;
        [Tooltip("Bounces slower than this (m/s) get no marker.")]
        [SerializeField] float minBounceSpeed = 1.5f;
        [Tooltip("Replay starts this many seconds before the last kick (or at the oldest frame).")]
        [SerializeField] float preRollSeconds = 0.5f;
        [SerializeField] bool autoMarkers = true;

        public static ReplayController Instance { get; private set; }

        public ReplayRecorder Recorder { get; private set; }
        public ReplayPlayback Playback { get; private set; }
        public bool InReplay => Playback != null && Playback.Active;
        public bool IsRecording => _host != null && _subscribed && !InReplay;

        /// <summary>Raised when replay starts (true) or ends (false).</summary>
        public event Action<bool> ReplayStateChanged;

        /// <summary>Raised when a marker was added (after merging).</summary>
        public event Action<ReplayMarker> MarkerAdded;

        SimulationHost _host;
        bool _subscribed;
        bool _pausedBeforeReplay;
        long _steps;
        readonly HashSet<object> _hooked = new HashSet<object>();
        readonly List<BallSimulator> _balls = new List<BallSimulator>();
        readonly Dictionary<ClothSystem, Action<int, ICollisionShape, NVector3, float>> _clothHandlers =
            new Dictionary<ClothSystem, Action<int, ICollisionShape, NVector3, float>>();
        readonly Dictionary<ReplayMarkerKind, float> _lastMarker = new Dictionary<ReplayMarkerKind, float>();

        static readonly IReadOnlyList<IReplayable> Empty = new IReplayable[0];

        /// <summary>The systems being recorded (the host's replayables).</summary>
        public IReadOnlyList<IReplayable> Sources => _host != null ? _host.Replayables : Empty;

        void Awake()
        {
            if (Instance == null) Instance = this;
        }

        void OnEnable() => TrySubscribe();

        void OnDisable()
        {
            if (InReplay) ExitReplay();
            if (_subscribed && _host != null && _host.Clock != null) _host.Clock.AfterStep -= OnAfterStep;
            _subscribed = false;
            UnhookAll();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void TrySubscribe()
        {
            if (_subscribed) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return;   // host not awake yet: retried in Update
            if (Recorder == null)
            {
                float stepsPerSecond = 1f / Mathf.Max(1e-4f, _host.Clock.FixedDt);
                int capacity = Mathf.Max(2, Mathf.CeilToInt(recordSeconds * stepsPerSecond / Mathf.Max(1, recordEveryNSteps)));
                Recorder = new ReplayRecorder(capacity, markerMergeWindow);
                Playback = new ReplayPlayback(Recorder);
            }
            _host.Clock.AfterStep += OnAfterStep;
            _subscribed = true;
        }

        void Update()
        {
            if (!_subscribed) TrySubscribe();
            if (!_subscribed) return;

            if (InReplay)
            {
                // Keep the live simulation frozen even if the UI toggles pause while replaying.
                if (_host.Settings != null && !_host.Settings.Paused) _host.Settings.Paused = true;
                // A system added or removed while replaying no longer matches the recording: go back to live.
                if (Sources.Count != _sourceCountAtEnter) { ExitReplay(); return; }
                Playback.Advance(Sources, Time.unscaledDeltaTime);
            }
        }

        void OnAfterStep(float dt, float time)
        {
            if (InReplay) return;
            if (autoMarkers) HookMarkerSources();
            _steps++;
            if (_steps % Mathf.Max(1, recordEveryNSteps) == 0) Recorder.Record(Sources, time);
        }

        // ---------- replay control ----------

        int _sourceCountAtEnter;

        /// <summary>Enters replay (simulation paused). Default start: just before the last kick, else the oldest frame.</summary>
        public bool EnterReplay(float? startTime = null, bool play = true)
        {
            if (InReplay || Recorder == null || Recorder.IsEmpty || _host == null) return false;
            _pausedBeforeReplay = _host.Settings != null && _host.Settings.Paused;
            if (_host.Settings != null) _host.Settings.Paused = true;
            _sourceCountAtEnter = Sources.Count;
            if (!Playback.Enter(Sources, startTime ?? DefaultStart(), play))
            {
                if (_host.Settings != null) _host.Settings.Paused = _pausedBeforeReplay;
                return false;
            }
            ReplayStateChanged?.Invoke(true);
            return true;
        }

        /// <summary>Leaves replay at the newest frame and restores the pause state from before.</summary>
        public void ExitReplay()
        {
            if (!InReplay) return;
            Playback.Exit(Sources);
            if (_host != null && _host.Settings != null) _host.Settings.Paused = _pausedBeforeReplay;
            ReplayStateChanged?.Invoke(false);
        }

        public void ToggleReplay()
        {
            if (InReplay) ExitReplay();
            else EnterReplay();
        }

        float DefaultStart()
        {
            var markers = Recorder.Markers;
            for (int i = markers.Count - 1; i >= 0; i--)
                if (markers[i].Kind == ReplayMarkerKind.Kick)
                    return Mathf.Max(Recorder.OldestTime, markers[i].Time - preRollSeconds);
            return Recorder.OldestTime;
        }

        /// <summary>Adds a marker at the current simulated time (or <paramref name="time"/>).</summary>
        public bool AddMarker(ReplayMarkerKind kind, string label = null, float? time = null)
        {
            if (Recorder == null || _host == null || _host.Clock == null) return false;
            float t = time ?? _host.Clock.Time;
            if (!Recorder.AddMarker(kind, t, label)) return false;
            _lastMarker[kind] = t;
            MarkerAdded?.Invoke(new ReplayMarker(t, kind, label));
            return true;
        }

        // ---------- automatic markers (stage-A contract events) ----------

        void HookMarkerSources()
        {
            var sources = Sources;
            for (int i = 0; i < sources.Count; i++)
            {
                var r = sources[i];
                if (r == null || _hooked.Contains(r)) continue;
                if (r is BallSimulator ball)
                {
                    ball.Kicked += OnKicked;
                    ball.Bounced += OnBounced;
                    _balls.Add(ball);
                    _hooked.Add(r);
                }
                else if (r is ClothSystem cloth)
                {
                    string id = cloth.ReplayId ?? "cloth";
                    bool isNet = id.IndexOf("net", StringComparison.OrdinalIgnoreCase) >= 0;
                    Action<int, ICollisionShape, NVector3, float> handler =
                        (particle, shape, normal, speed) => OnClothContact(shape, isNet, id);
                    cloth.Contact += handler;
                    _clothHandlers[cloth] = handler;
                    _hooked.Add(r);
                }
            }
        }

        void UnhookAll()
        {
            foreach (var ball in _balls)
            {
                if (ball == null) continue;
                ball.Kicked -= OnKicked;
                ball.Bounced -= OnBounced;
            }
            _balls.Clear();
            foreach (var pair in _clothHandlers)
                if (pair.Key != null) pair.Key.Contact -= pair.Value;
            _clothHandlers.Clear();
            _hooked.Clear();
        }

        void OnKicked(BallState state)
        {
            if (InReplay) return;
            AddMarker(ReplayMarkerKind.Kick, $"{state.Velocity.Length():F1} m/s");
        }

        void OnBounced(NVector3 point, NVector3 normal, float speed)
        {
            if (InReplay || speed < minBounceSpeed || RecentlyMarked(ReplayMarkerKind.Bounce)) return;
            AddMarker(ReplayMarkerKind.Bounce, $"{speed:F1} m/s");
        }

        void OnClothContact(ICollisionShape shape, bool isNet, string id)
        {
            // Only the ball (a sphere) counts: ground planes and poles touch the cloth all the time.
            if (InReplay || !(shape is SphereShape)) return;
            var kind = isNet ? ReplayMarkerKind.NetContact : ReplayMarkerKind.Custom;
            if (RecentlyMarked(kind)) return;   // Contact fires per particle per step: skip before allocating
            AddMarker(kind, isNet ? "net" : id + " contact");
        }

        bool RecentlyMarked(ReplayMarkerKind kind)
        {
            if (_host == null || _host.Clock == null) return true;
            return _lastMarker.TryGetValue(kind, out float last) && _host.Clock.Time - last < markerMergeWindow
                   && _host.Clock.Time >= last;
        }
    }
}
