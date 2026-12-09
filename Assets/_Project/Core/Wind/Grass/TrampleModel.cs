using System;
using System.Numerics;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// Trample map rules: reference implementation of Rendering/Grass/GrassTrample.compute.
    /// A texel stores (dir.x·a, dir.z·a, a) where a ∈ [0, 1] is how flat the grass is. Every step all channels
    /// decay by exp(−dt/τ) (the grass recovers), then each stamper (ball, feet) writes its push where it is
    /// flatter than what is already stored.
    /// </summary>
    public static class TrampleModel
    {
        /// <summary>Default recovery time constant τ, simulated seconds.</summary>
        public const float DefaultRecoveryTime = 2.5f;

        /// <summary>Multiplier applied to a texel after <paramref name="dt"/> seconds.</summary>
        public static float RecoveryFactor(float dt, float recoveryTime) =>
            recoveryTime <= 0f ? 0f : MathF.Exp(-MathF.Max(0f, dt) / recoveryTime);

        /// <summary>Push of a sphere (ball/foot) on the grass at ground point <paramref name="texel"/> (x, z).</summary>
        /// <param name="center">Sphere centre (world).</param>
        /// <param name="radius">Sphere radius, m.</param>
        /// <param name="velocity">Horizontal velocity (x, z), m/s: rolling pushes blades forward.</param>
        /// <param name="grassHeight">Blade height, m: a sphere whose bottom is above it touches nothing.</param>
        public static bool Stamp(Vector2 texel, Vector3 center, float radius, Vector2 velocity, float grassHeight,
            out Vector2 direction, out float amount)
        {
            direction = Vector2.Zero;
            amount = 0f;
            float bottom = center.Y - radius;
            float contact = Clamp01(1f - bottom / MathF.Max(1e-3f, grassHeight));
            if (contact <= 0f || radius <= 0f) return false;

            float footprint = radius * (0.5f + 0.75f * contact);
            Vector2 d = texel - new Vector2(center.X, center.Z);
            float dist = d.Length();
            if (dist >= footprint) return false;

            float q = dist / footprint;
            amount = contact * (1f - q * q);
            Vector2 radial = dist > 1e-4f ? d / dist : Vector2.Zero;
            float speed = velocity.Length();
            Vector2 forward = speed > 0.2f ? velocity / speed : Vector2.Zero;
            Vector2 dir = radial * 0.6f + forward * 0.8f;
            float len = dir.Length();
            direction = len > 1e-4f ? dir / len : Vector2.Zero;
            return amount > 0f;
        }

        /// <summary>Texel value after a stamp: keeps whichever is flatter.</summary>
        public static Vector3 Apply(Vector3 texelValue, Vector2 direction, float amount) =>
            amount > texelValue.Z ? new Vector3(direction.X * amount, direction.Y * amount, amount) : texelValue;

        static float Clamp01(float x) => x < 0f ? 0f : (x > 1f ? 1f : x);
    }
}
