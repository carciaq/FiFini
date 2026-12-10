using System;
using System.Collections.Generic;

namespace Fifini.Core.Time
{
    /// <summary>
    /// Fixed-timestep clock with an accumulator. Simulations never use the engine's frame delta or
    /// Time.timeScale: slow motion is applied here by scaling how much simulated time each real second adds,
    /// so every system takes the same fixed steps whatever the playback speed.
    /// </summary>
    public sealed class SimClock
    {
        readonly List<ISimulated> _systems = new List<ISimulated>();
        float _accumulator;

        /// <summary>
        /// Default cap of steps per <see cref="Advance"/>. At 120 Hz, 3 steps keep real time down to 40 fps; a slower
        /// frame makes the simulation run slightly slower than real time instead of piling up more steps per frame
        /// (with 8, a 25 ms step made every frame 200 ms long — the "spiral of death" seen in the Stage D benchmark).
        /// </summary>
        public const int DefaultMaxStepsPerAdvance = 3;

        public SimClock(float fixedDt = 1f / 120f, int maxStepsPerAdvance = DefaultMaxStepsPerAdvance)
        {
            if (fixedDt <= 0f) throw new ArgumentOutOfRangeException(nameof(fixedDt));
            FixedDt = fixedDt;
            MaxStepsPerAdvance = maxStepsPerAdvance;
        }

        int _maxSteps = DefaultMaxStepsPerAdvance;

        /// <summary>Simulated seconds per step.</summary>
        public float FixedDt { get; }

        /// <summary>Upper bound of steps per <see cref="Advance"/>, avoids the "spiral of death" after a hitch.</summary>
        /// <remarks>Clamped to at least 1, so the clock can never stall.</remarks>
        public int MaxStepsPerAdvance
        {
            get => _maxSteps;
            set => _maxSteps = System.Math.Max(1, value);
        }

        /// <summary>Steps dropped because of <see cref="MaxStepsPerAdvance"/> since the last <see cref="Reset"/>
        /// (Stage D diagnostics: a growing value means the frame is too slow for the simulation).</summary>
        public long DroppedSteps { get; private set; }

        /// <summary>Optional hook called around every system's step (Stage D profiling). Null = no overhead.</summary>
        public ISimStepObserver StepObserver { get; set; }

        /// <summary>1 = real time, 0.25 = slow motion, 0 = paused.</summary>
        public float TimeScale { get; set; } = 1f;

        public bool Paused { get; set; }

        /// <summary>Total simulated time.</summary>
        public float Time { get; private set; }

        public long StepCount { get; private set; }

        /// <summary>0..1 fraction of a step left in the accumulator, for render interpolation.</summary>
        public float Alpha => _accumulator / FixedDt;

        public event Action<float, float> AfterStep;

        public void Register(ISimulated system)
        {
            if (system != null && !_systems.Contains(system)) _systems.Add(system);
        }

        public void Unregister(ISimulated system) => _systems.Remove(system);

        /// <summary>Feed real elapsed seconds; returns the number of fixed steps taken.</summary>
        public int Advance(float realDeltaSeconds)
        {
            // NaN/∞ guards: a non-finite delta or time scale would poison the accumulator and freeze the clock.
            if (!float.IsFinite(_accumulator)) _accumulator = 0f;
            if (Paused || !(TimeScale > 0f) || !float.IsFinite(TimeScale)) return 0;
            if (!(realDeltaSeconds > 0f) || !float.IsFinite(realDeltaSeconds)) return 0;
            _accumulator += realDeltaSeconds * TimeScale;
            if (!float.IsFinite(_accumulator)) _accumulator = 0f;   // e.g. a huge delta × huge time scale
            int steps = 0;
            while (_accumulator >= FixedDt && steps < MaxStepsPerAdvance)
            {
                StepOnce();
                _accumulator -= FixedDt;
                steps++;
            }
            if (steps == MaxStepsPerAdvance && _accumulator > FixedDt)
            {
                DroppedSteps += (long)(_accumulator / FixedDt);
                _accumulator = 0f; // drop backlog (spiral-of-death guard)
            }
            return steps;
        }

        /// <summary>Takes exactly one fixed step, ignoring pause/time scale (used for frame-by-frame stepping).</summary>
        public void StepOnce()
        {
            var observer = StepObserver;
            if (observer == null)
            {
                for (int i = 0; i < _systems.Count; i++) _systems[i].Step(FixedDt, Time);
            }
            else
            {
                for (int i = 0; i < _systems.Count; i++)
                {
                    var system = _systems[i];
                    observer.BeforeStep(system);
                    try { system.Step(FixedDt, Time); }
                    finally { observer.AfterStep(system); }
                }
            }
            Time += FixedDt;
            StepCount++;
            AfterStep?.Invoke(FixedDt, Time);
        }

        public void Reset()
        {
            _accumulator = 0f;
            Time = 0f;
            StepCount = 0;
            DroppedSteps = 0;
        }
    }
}
