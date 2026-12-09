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

        public SimClock(float fixedDt = 1f / 120f, int maxStepsPerAdvance = 8)
        {
            if (fixedDt <= 0f) throw new ArgumentOutOfRangeException(nameof(fixedDt));
            FixedDt = fixedDt;
            MaxStepsPerAdvance = maxStepsPerAdvance;
        }

        /// <summary>Simulated seconds per step.</summary>
        public float FixedDt { get; }

        /// <summary>Upper bound of steps per <see cref="Advance"/>, avoids the "spiral of death" after a hitch.</summary>
        public int MaxStepsPerAdvance { get; set; }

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
            if (Paused || TimeScale <= 0f || realDeltaSeconds <= 0f) return 0;
            _accumulator += realDeltaSeconds * TimeScale;
            int steps = 0;
            while (_accumulator >= FixedDt && steps < MaxStepsPerAdvance)
            {
                StepOnce();
                _accumulator -= FixedDt;
                steps++;
            }
            if (steps == MaxStepsPerAdvance && _accumulator > FixedDt) _accumulator = 0f; // drop backlog
            return steps;
        }

        /// <summary>Takes exactly one fixed step, ignoring pause/time scale (used for frame-by-frame stepping).</summary>
        public void StepOnce()
        {
            for (int i = 0; i < _systems.Count; i++) _systems[i].Step(FixedDt, Time);
            Time += FixedDt;
            StepCount++;
            AfterStep?.Invoke(FixedDt, Time);
        }

        public void Reset()
        {
            _accumulator = 0f;
            Time = 0f;
            StepCount = 0;
        }
    }
}
