using System;

namespace Fifini.Core.Diagnostics
{
    /// <summary>The systems timed separately for the HUD and the benchmark.</summary>
    public enum SimSystem
    {
        ClothFlag, ClothNet, ClothShirt, Ball, Grass, SetPieces, Player, Other,
    }

    /// <summary>
    /// Per-system time per frame. The runtime adds elapsed stopwatch ticks while a system runs
    /// (<see cref="Add"/>) and closes the frame once (<see cref="EndFrame"/>); readers get the last frame's ms and an
    /// exponentially smoothed value for a steady HUD. Fixed arrays: no allocation after construction. Owned by Stage D.
    /// </summary>
    public sealed class SystemTimings
    {
        public static readonly int Count = Enum.GetValues(typeof(SimSystem)).Length;

        readonly long[] _ticks = new long[Count];
        readonly float[] _lastMs = new float[Count];
        readonly float[] _smoothedMs = new float[Count];

        /// <summary>Smoothing factor per frame (0 = frozen, 1 = no smoothing).</summary>
        public float Smoothing = 0.1f;

        public void Add(SimSystem system, long ticks)
        {
            if (ticks > 0) _ticks[(int)system] += ticks;
        }

        /// <summary>Closes a frame: converts the ticks gathered since the last call to ms.</summary>
        public void EndFrame(long ticksPerSecond)
        {
            double toMs = ticksPerSecond > 0 ? 1000.0 / ticksPerSecond : 0.0;
            float a = System.Math.Clamp(Smoothing, 0f, 1f);
            for (int i = 0; i < Count; i++)
            {
                float ms = (float)(_ticks[i] * toMs);
                _lastMs[i] = ms;
                _smoothedMs[i] += (ms - _smoothedMs[i]) * a;
                _ticks[i] = 0;
            }
        }

        public float LastMs(SimSystem system) => _lastMs[(int)system];

        public float SmoothedMs(SimSystem system) => _smoothedMs[(int)system];

        /// <summary>Sum of the last frame over every system, ms.</summary>
        public float TotalLastMs
        {
            get { float t = 0f; for (int i = 0; i < Count; i++) t += _lastMs[i]; return t; }
        }

        public void Reset()
        {
            Array.Clear(_ticks, 0, Count);
            Array.Clear(_lastMs, 0, Count);
            Array.Clear(_smoothedMs, 0, Count);
        }
    }
}
