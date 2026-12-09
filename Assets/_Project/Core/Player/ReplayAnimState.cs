using System;

namespace Fifini.Core.Player
{
    /// <summary>
    /// Replay encoding of "which animator state, at which normalized time" that survives the recorder's linear
    /// blending between two frames. Three floats: index, index², normalized time. A blend of two frames of the same
    /// state keeps index integral and index² = index², so the time can be blended too (Unity's normalized time counts
    /// loops, so it is monotonic inside one state). A blend across a state change is detected (index not integral,
    /// or index² ≠ index² as when states 1 and 3 blend to "2") and reported as not decodable: the caller keeps the
    /// current pose for that frame instead of snapping to a wrong state or time.
    /// </summary>
    public static class ReplayAnimState
    {
        public const int Size = 3;
        const float Tolerance = 1e-3f;

        public static void Encode(int stateIndex, float normalizedTime, Span<float> dst)
        {
            dst[0] = stateIndex;
            dst[1] = (float)stateIndex * stateIndex;
            dst[2] = normalizedTime;
        }

        /// <summary>True when the values describe one state (not a blend across a change); index −1 = unknown state.</summary>
        public static bool TryDecode(ReadOnlySpan<float> src, out int stateIndex, out float normalizedTime)
        {
            float a = src[0], b = src[1];
            stateIndex = (int)MathF.Round(a);
            normalizedTime = MathF.Max(0f, src[2]);
            if (!float.IsFinite(a) || !float.IsFinite(b) || !float.IsFinite(src[2])) return false;
            if (MathF.Abs(a - stateIndex) > Tolerance) return false;
            float square = (float)stateIndex * stateIndex;
            return MathF.Abs(b - square) <= Tolerance * MathF.Max(1f, square);
        }
    }
}
