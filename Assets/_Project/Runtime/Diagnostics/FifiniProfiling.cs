using System;
using System.Collections.Generic;
using System.Diagnostics;
using Fifini.Core.Ball;
using Fifini.Core.Diagnostics;
using Fifini.Core.SetPieces;
using Fifini.Core.Time;
using Fifini.Runtime.Cloth;
using Unity.Profiling;
using UnityEngine;

namespace Fifini.Runtime.Diagnostics
{
    /// <summary>
    /// Per-system cost (Stage D). Every simulation step taken by <see cref="SimClock"/> is wrapped in a Unity
    /// <see cref="ProfilerMarker"/> named "FiFini.&lt;System&gt;" (Profiler ▸ CPU ▸ Hierarchy / Timeline) and timed with a
    /// stopwatch into <see cref="Timings"/> for the HUD and the benchmark. Code that runs outside the clock (grass
    /// dispatch, set-piece director, player animation) uses <see cref="Measure"/>.
    /// The stopwatch timings also work in release builds, where ProfilerMarkers are compiled out.
    /// </summary>
    public static class FifiniProfiling
    {
        static readonly ProfilerMarker[] Markers = CreateMarkers();
        static readonly ProfilerMarker SimulationMarker = new ProfilerMarker("FiFini.Simulation");

        /// <summary>Per-system ms of the last closed frame (and smoothed).</summary>
        public static SystemTimings Timings { get; } = new SystemTimings();

        /// <summary>The observer installed on the host's clock.</summary>
        public static SimStepProfiler StepProfiler { get; } = new SimStepProfiler();

        /// <summary>Time spent in the whole clock advance (all systems) last frame, ms.</summary>
        public static float LastSimulationMs { get; private set; }

        /// <summary>Fixed steps taken last frame.</summary>
        public static int LastSimSteps { get; private set; }

        static ProfilerMarker[] CreateMarkers()
        {
            var names = Enum.GetNames(typeof(SimSystem));
            var markers = new ProfilerMarker[names.Length];
            for (int i = 0; i < names.Length; i++) markers[i] = new ProfilerMarker("FiFini." + names[i]);
            return markers;
        }

        internal static ProfilerMarker Marker(SimSystem system) => Markers[(int)system];

        /// <summary><c>using (FifiniProfiling.Measure(SimSystem.Grass)) { ... }</c> — no allocation.</summary>
        public static Scope Measure(SimSystem system) => new Scope(system);

        /// <summary>Wraps the host's clock advance (called by <see cref="SimulationHost"/>).</summary>
        public static int AdvanceClock(SimClock clock, float realDelta)
        {
            long start = Stopwatch.GetTimestamp();
            SimulationMarker.Begin();
            int steps;
            try { steps = clock.Advance(realDelta); }
            finally { SimulationMarker.End(); }
            LastSimulationMs = (float)((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
            LastSimSteps = steps;
            return steps;
        }

        /// <summary>Closes the frame's per-system timings (called once per frame by the host, before stepping).</summary>
        public static void EndFrame() => Timings.EndFrame(Stopwatch.Frequency);

        public readonly struct Scope : IDisposable
        {
            readonly SimSystem _system;
            readonly long _start;

            public Scope(SimSystem system)
            {
                _system = system;
                _start = Stopwatch.GetTimestamp();
                Markers[(int)system].Begin();
            }

            public void Dispose()
            {
                Markers[(int)_system].End();
                Timings.Add(_system, Stopwatch.GetTimestamp() - _start);
            }
        }
    }

    /// <summary>
    /// <see cref="ISimStepObserver"/> that maps each registered system to a <see cref="SimSystem"/> (cached per
    /// instance, so the per-step cost is one dictionary lookup) and times it.
    /// </summary>
    public sealed class SimStepProfiler : ISimStepObserver
    {
        readonly Dictionary<ISimulated, SimSystem> _kinds = new Dictionary<ISimulated, SimSystem>(32);
        SimSystem _current;
        long _start;

        public void BeforeStep(ISimulated system)
        {
            if (system == null) return;
            if (!_kinds.TryGetValue(system, out _current))
            {
                _current = Classify(system);
                if (_kinds.Count > 256) _kinds.Clear();   // systems come and go (rebuilt cloth): keep it bounded
                _kinds[system] = _current;
            }
            FifiniProfiling.Marker(_current).Begin();
            _start = Stopwatch.GetTimestamp();
        }

        public void AfterStep(ISimulated system)
        {
            if (system == null) return;
            FifiniProfiling.Timings.Add(_current, Stopwatch.GetTimestamp() - _start);
            FifiniProfiling.Marker(_current).End();
        }

        static SimSystem Classify(ISimulated system)
        {
            switch (system)
            {
                case ClothComponent cloth:
                    return cloth.Preset == ClothPresetSlot.Net ? SimSystem.ClothNet
                         : cloth.Preset == ClothPresetSlot.Shirt ? SimSystem.ClothShirt
                         : SimSystem.ClothFlag;
                case BallSimulator _:
                    return SimSystem.Ball;
                case SetPieceSequence _:
                    return SimSystem.SetPieces;
            }
            // Runtime types of other workstreams, matched by namespace to avoid a dependency web.
            string ns = system.GetType().Namespace ?? "";
            if (ns.EndsWith(".Player", StringComparison.Ordinal)) return SimSystem.Player;
            if (ns.EndsWith(".SetPieces", StringComparison.Ordinal)) return SimSystem.SetPieces;
            if (ns.EndsWith(".Grass", StringComparison.Ordinal)) return SimSystem.Grass;
            if (ns.EndsWith(".Ball", StringComparison.Ordinal)) return SimSystem.Ball;
            return SimSystem.Other;
        }

        public void Clear() => _kinds.Clear();
    }
}
