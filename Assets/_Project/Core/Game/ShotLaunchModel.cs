using System;
using System.Numerics;
using Fifini.Core.Ball;

namespace Fifini.Core.Game
{
    /// <summary>
    /// G2a: <see cref="ShotIntent"/> → launch velocity and spin for <see cref="BallSimulator.Kick"/>.
    /// <list type="bullet">
    /// <item>Speed = lerp(<see cref="MinSpeed"/>, <see cref="MaxSpeed"/>, Power) — 18–32 m/s by default.</item>
    /// <item>Launch angle above the horizontal = lerp(<see cref="MinLaunchAngleDegrees"/>,
    /// <see cref="MaxLaunchAngleDegrees"/>, Lift).</item>
    /// <item>Side spin ω_y = Curve · <see cref="MaxSideSpin"/> (along +Y). <see cref="BallSimulator"/>'s Magnus force is
    /// ∝ ω × v, and +Y × d = (d.Z, 0, −d.X) is the kicker's right for a horizontal direction d (the same right as
    /// <see cref="ShotContext.BehindBall"/>), so a positive Curve bends the ball right — toward −X on a shot at goal.</item>
    /// <item>Top spin = Lift · <see cref="MaxTopSpin"/> about the kicker's right axis (+Y × d), which makes the ball
    /// dip (same convention as <see cref="ShotRequest.TopSpin"/>): lofted shots come down under the bar.</item>
    /// </list>
    /// The total spin is capped so the spin ratio rω/|v| stays at most <see cref="MaxSpinRatio"/>.
    /// </summary>
    public sealed class ShotLaunchModel : IShotLaunchModel
    {
        /// <summary>m/s at Power = 0.</summary>
        public float MinSpeed = 18f;
        /// <summary>m/s at Power = 1.</summary>
        public float MaxSpeed = 32f;

        /// <summary>Launch angle above the horizontal at Lift = 0, degrees.</summary>
        public float MinLaunchAngleDegrees = 2f;
        /// <summary>Launch angle above the horizontal at Lift = 1, degrees.</summary>
        public float MaxLaunchAngleDegrees = 28f;

        /// <summary>|side spin| at |Curve| = 1, rad/s (≈ 9 rev/s, a strong curler).</summary>
        public float MaxSideSpin = 55f;

        /// <summary>Top spin at Lift = 1, rad/s.</summary>
        public float MaxTopSpin = 20f;

        /// <summary>Largest spin ratio rω/|v| (physical kicks stay well under ~0.5).</summary>
        public float MaxSpinRatio = 0.4f;

        /// <summary>Hard physical limits the tunables are clamped to.</summary>
        public const float SpeedLimitLow = 5f, SpeedLimitHigh = 40f, AngleLimitDegrees = 60f, SpinLimit = 100f;

        public ShotLaunch ToLaunch(ShotIntent intent, ShotContext context, BallParams ball)
        {
            Vector3 fallback = context.AimForward;
            if (new Vector3(fallback.X, 0f, fallback.Z).LengthSquared() < 1e-12f || !Finite(fallback))
                fallback = new Vector3(-context.BallPosition.X, 0f, -context.BallPosition.Z);
            var i = intent.Clamped(fallback);
            Vector3 d = i.Direction;

            float minSpeed = Limit(MinSpeed, SpeedLimitLow, SpeedLimitHigh, 18f);
            float maxSpeed = System.Math.Max(minSpeed, Limit(MaxSpeed, SpeedLimitLow, SpeedLimitHigh, 32f));
            float speed = minSpeed + (maxSpeed - minSpeed) * i.Power;

            float minAngle = Limit(MinLaunchAngleDegrees, 0f, AngleLimitDegrees, 2f);
            float maxAngle = System.Math.Max(minAngle, Limit(MaxLaunchAngleDegrees, 0f, AngleLimitDegrees, 28f));
            float angle = (minAngle + (maxAngle - minAngle) * i.Lift) * MathF.PI / 180f;

            Vector3 velocity = (d * MathF.Cos(angle) + Vector3.UnitY * MathF.Sin(angle)) * speed;

            Vector3 right = new Vector3(d.Z, 0f, -d.X); // = +Y × d
            float side = i.Curve * Limit(MaxSideSpin, 0f, SpinLimit, 55f);
            float top = i.Lift * Limit(MaxTopSpin, 0f, SpinLimit, 20f);
            Vector3 spin = Vector3.UnitY * side + right * top;

            float radius = ball != null && ball.Radius > 1e-3f && float.IsFinite(ball.Radius) ? ball.Radius : 0.11f;
            float maxOmega = Limit(MaxSpinRatio, 0f, 1f, 0.4f) * speed / radius;
            float omega = spin.Length();
            if (omega > maxOmega && omega > 0f) spin *= maxOmega / omega;

            return new ShotLaunch { Velocity = velocity, AngularVelocity = spin };
        }

        /// <summary>Launch speed (m/s) for a power, with the current tunables.</summary>
        public float SpeedFor(float power) =>
            ToLaunch(new ShotIntent { Direction = -Vector3.UnitZ, Power = power }, default, null).Velocity.Length();

        static float Limit(float v, float lo, float hi, float fallback) =>
            float.IsFinite(v) ? System.Math.Clamp(v, lo, hi) : fallback;

        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }
}
