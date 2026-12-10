using System.Collections.Generic;
using Fifini.Core.Settings;
using Fifini.Core.Time;
using Fifini.Runtime.Diagnostics;
using UnityEngine;

namespace Fifini.Runtime
{
    /// <summary>
    /// Owns the simulation: the shared <see cref="SimSettings"/>, the fixed-step <see cref="SimClock"/> and the
    /// list of replayable systems. One per scene. Systems (cloth, ball, ...) register in OnEnable and unregister
    /// in OnDisable. Nothing in the simulation reads Time.deltaTime directly: they all step through this clock.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public sealed class SimulationHost : MonoBehaviour
    {
        [Tooltip("Physics steps per simulated second.")]
        [SerializeField] int stepsPerSecond = 120;

        [Tooltip("Most physics steps taken in one frame. A slower frame slows the simulation down a little instead " +
                 "of taking more steps (which would make the next frame even slower).")]
        [SerializeField] int maxStepsPerFrame = SimClock.DefaultMaxStepsPerAdvance;

        public static SimulationHost Instance { get; private set; }

        public SimSettings Settings { get; private set; }
        public SimClock Clock { get; private set; }
        public IReadOnlyList<IReplayable> Replayables => _replayables;

        /// <summary>Raised after the clock advanced this frame (Update), with the number of steps taken.</summary>
        public event System.Action<int> Advanced;

        readonly List<IReplayable> _replayables = new List<IReplayable>();

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[FiFini] More than one SimulationHost in the scene; disabling this one.", this);
                enabled = false;
                return;
            }
            Instance = this;
            Settings = new SimSettings();
            Clock = new SimClock(1f / Mathf.Max(30, stepsPerSecond), Mathf.Max(1, maxStepsPerFrame));
            // Stage D: per-system ProfilerMarkers + stopwatch timings for the HUD and the benchmark.
            FifiniProfiling.StepProfiler.Clear();
            Clock.StepObserver = FifiniProfiling.StepProfiler;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            Clock.TimeScale = Settings.TimeScale;
            Clock.Paused = Settings.Paused;
            FifiniProfiling.EndFrame();   // closes last frame's per-system timings (sim, grass, director, player)
            int steps = FifiniProfiling.AdvanceClock(Clock, Time.unscaledDeltaTime);
            WindShaderGlobals.Push(Settings.Wind, Clock.Time);
            Advanced?.Invoke(steps);
        }

        public void Register(ISimulated system, IReplayable replayable = null)
        {
            Clock.Register(system);
            if (replayable != null && !_replayables.Contains(replayable)) _replayables.Add(replayable);
        }

        public void Unregister(ISimulated system, IReplayable replayable = null)
        {
            Clock?.Unregister(system);
            if (replayable != null) _replayables.Remove(replayable);
        }

        /// <summary>Finds the host even before its Awake ran (e.g. from another component's OnEnable).</summary>
        public static SimulationHost Find()
        {
            if (Instance != null) return Instance;
            return FindFirstObjectByType<SimulationHost>();
        }
    }
}
