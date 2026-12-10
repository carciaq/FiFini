using System;
using System.Numerics;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// How the grass sways: reference implementation of <c>FifiniGrassBend</c> in Rendering/Grass/GrassCommon.hlsl.
    /// The result is the horizontal tip offset as a fraction of the grass height; the shell shader shears its upper
    /// layers by it (<see cref="ShellOffset"/>: offset · height · h², h = layer height 0..1).
    ///
    /// Aerodynamic drag grows with v², a stiffer blade bends less, and the bend saturates:
    ///   b = MaxBend · (1 − exp(−DragResponse · |v|² / stiffness)),  along v.
    /// Spring-like recovery: v = w(t) + Overshoot · (w(t) − w(t − lag)), so when a gust drops the grass swings
    /// back past its rest pose instead of following the wind instantly.
    /// </summary>
    public static class GrassBending
    {
        public const float MaxBend = 0.85f;
        public const float DragResponse = 0.02f;   // s²/m²
        public const float Overshoot = 0.6f;
        public const float SwayLag = 0.35f;        // s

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

        /// <summary>Horizontal offset (m) of shell layer <paramref name="h"/> (0..1) for a tip offset
        /// <paramref name="tipOffset"/> (fraction of the height) and grass height <paramref name="height"/> (m).
        /// Quadratic in h: the root stays put, the tips move most (same as the shell shader).</summary>
        public static Vector2 ShellOffset(Vector2 tipOffset, float h, float height)
        {
            float k = MathF.Max(0f, MathF.Min(1f, h));
            return tipOffset * (height * k * k);
        }
    }
}
