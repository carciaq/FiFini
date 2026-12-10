using System.Collections.Generic;
using System.Numerics;

namespace Fifini.Core.Game
{
    /// <summary>
    /// One sample of the mouse drag. <see cref="Screen"/> is in screen units divided by the screen height
    /// (origin bottom-left, +Y up, so a swipe has the same shape at any resolution); <see cref="Time"/> in seconds.
    /// </summary>
    public struct SwipeSample
    {
        public Vector2 Screen;
        public float Time;

        public SwipeSample(Vector2 screen, float time) { Screen = screen; Time = time; }
    }

    /// <summary>The whole drag from press on the ball to release. Filled by the runtime input (G2a).</summary>
    public sealed class ShotSwipe
    {
        readonly List<SwipeSample> _samples = new List<SwipeSample>();

        public IReadOnlyList<SwipeSample> Samples => _samples;
        public int Count => _samples.Count;

        /// <summary>Adds a sample; ignored if non-finite or earlier than the last one.</summary>
        public bool Add(SwipeSample sample)
        {
            if (!float.IsFinite(sample.Screen.X) || !float.IsFinite(sample.Screen.Y) || !float.IsFinite(sample.Time)) return false;
            if (_samples.Count > 0 && sample.Time < _samples[_samples.Count - 1].Time) return false;
            _samples.Add(sample);
            return true;
        }

        public void Clear() => _samples.Clear();

        /// <summary>Seconds from first to last sample.</summary>
        public float Duration => _samples.Count < 2 ? 0f : _samples[_samples.Count - 1].Time - _samples[0].Time;

        /// <summary>Straight line from first to last sample.</summary>
        public Vector2 Chord => _samples.Count < 2 ? Vector2.Zero : _samples[_samples.Count - 1].Screen - _samples[0].Screen;

        /// <summary>Length along the drawn path.</summary>
        public float PathLength
        {
            get
            {
                float length = 0f;
                for (int i = 1; i < _samples.Count; i++) length += Vector2.Distance(_samples[i - 1].Screen, _samples[i].Screen);
                return length;
            }
        }
    }
}
