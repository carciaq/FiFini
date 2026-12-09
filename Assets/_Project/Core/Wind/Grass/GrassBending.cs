using System;
using System.Numerics;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// How a blade bends: reference implementation of <c>FifiniGrassBend</c> / <c>FifiniTrampleCombine</c> in
    /// Rendering/Grass/GrassCommon.hlsl. The result is the horizontal tip offset as a fraction of the blade height.
    ///
    /// Aerodynamic drag grows with v², a stiffer blade bends less, and the bend saturates:
    ///   b = MaxBend · (1 − exp(−DragResponse · |v|² / stiffness)),  along v.
    /// Spring-like recovery: v = w(t) + Overshoot · (w(t) − w(t − lag)), so when a gust drops the blade swings
    /// back past its rest pose instead of following the wind instantly.
    /// </summary>
    public static class GrassBending
    {
        public const float MaxBend = 0.85f;
        public const float DragResponse = 0.02f;   // s²/m²
        public const float Overshoot = 0.6f;
        public const float SwayLag = 0.35f;        // s
        public const float MaxTotalBend = 0.95f;   // wind + trample, fraction of height

        /// <summary>Horizontal tip offset (x, z) / height from the wind now and <see cref="SwayLag"/> ago.</summary>
        public static Vector2 TipOffset(Vector3 windNow, Vector3 windLagged, float stiffness)
        {
            float vx = windNow.X + Overshoot * (windNow.X - windLagged.X);
            float vz = windNow.Z + Overshoot * (windNow.Z - windLagged.Z);
            float speed2 = vx * vx + vz * vz;
            if (speed2 < 1e-8f) return Vector2.Zero;
            float b = MaxBend * (1f - MathF.Exp(-DragResponse * speed2 / MathF.Max(0.05f, stiffness)));
            float inv = 1f / MathF.Sqrt(speed2);
            return new Vector2(vx * inv * b, vz * inv * b);
        }

        /// <summary>Adds the trample push (direction·amount from the trample map) and clamps the total bend.</summary>
        public static Vector2 Combine(Vector2 windOffset, Vector2 trampleDirTimesAmount, float trampleAmount)
        {
            // Flattened blades follow the trample direction and ignore most of the wind.
            Vector2 b = windOffset * (1f - 0.8f * Clamp01(trampleAmount)) + trampleDirTimesAmount * MaxTotalBend;
            float len = b.Length();
            return len > MaxTotalBend ? b * (MaxTotalBend / len) : b;
        }

        /// <summary>Tip height / blade height for a horizontal offset (keeps the blade length roughly constant).</summary>
        public static float TipHeight(Vector2 offset) => MathF.Sqrt(MathF.Max(0.0025f, 1f - offset.LengthSquared()));

        static float Clamp01(float x) => x < 0f ? 0f : (x > 1f ? 1f : x);
    }
}
