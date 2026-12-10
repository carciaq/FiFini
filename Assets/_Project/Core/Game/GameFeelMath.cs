using System;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>
    /// G3b: pure helpers behind the game-feel effects (Runtime/Game/Feel): goal-frame contact test for ball bounces,
    /// impact loudness/shake from a speed, and <see cref="GameFeelEnvelope"/> (attack / hold / release curve used for the
    /// goal slow motion and the goal flash).
    /// </summary>
    public static class GameFeelMath
    {
        /// <summary>Extra distance (m) accepted around the post/crossbar surface for a contact point.</summary>
        public const float FrameContactTolerance = 0.05f;

        /// <summary>
        /// True if a ball contact point (<c>BallSimulator.Bounced</c>) lies on the goal frame: on a post (axis at
        /// x = ±(GoalWidth/2 + r), z = 0, from the ground to the crossbar) or on the crossbar (axis at y = GoalHeight + r,
        /// z = 0), r = half the post diameter. Ground bounces and wall capsules return false.
        /// </summary>
        public static bool IsGoalFrameContact(Vector3 point, float tolerance = FrameContactTolerance)
        {
            if (!IsFinite(point)) return false;
            float r = PitchGeometry.PostDiameter / 2f;
            float postX = PitchGeometry.GoalWidth / 2f + r;
            float barY = PitchGeometry.GoalHeight + r;
            float reach = r + MathF.Max(0f, tolerance);

            // Posts: distance to the vertical axis in the XZ plane, within the post's height (the ground is excluded:
            // a ground bounce has y ≈ 0 but lies far from the post axis anyway unless it is right at its foot).
            float dx = MathF.Abs(point.X) - postX;
            bool post = dx * dx + point.Z * point.Z <= reach * reach && point.Y > 0.02f && point.Y <= barY + reach;

            // Crossbar: distance to the horizontal axis in the YZ plane, between the posts.
            float dy = point.Y - barY;
            bool bar = dy * dy + point.Z * point.Z <= reach * reach && MathF.Abs(point.X) <= postX + reach;
            return post || bar;
        }

        /// <summary>
        /// Loudness / shake factor 0..1 of an impact: 0 below <paramref name="minSpeed"/>, then from
        /// <paramref name="floor"/> up to 1 at <paramref name="fullSpeed"/> (square-root curve, so soft hits stay audible).
        /// </summary>
        public static float ImpactGain(float speed, float minSpeed, float fullSpeed, float floor = 0.15f)
        {
            if (!(speed >= minSpeed) || !float.IsFinite(speed)) return 0f;
            float span = MathF.Max(1e-4f, fullSpeed - minSpeed);
            float t = System.Math.Clamp((speed - minSpeed) / span, 0f, 1f);
            float f = System.Math.Clamp(floor, 0f, 1f);
            return f + (1f - f) * MathF.Sqrt(t);
        }

        /// <summary>Hermite smoothstep of <paramref name="t"/> clamped to 0..1.</summary>
        public static float Smooth01(float t)
        {
            t = System.Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }

    /// <summary>
    /// Attack → hold → release envelope 0..1 over real (unscaled) time, without allocations. <see cref="Start"/> begins
    /// it (restarting keeps the current value continuous), <see cref="Advance"/> moves it on and returns the value; when
    /// it is over <see cref="Active"/> turns false and the value is 0. The goal slow motion uses
    /// <c>TimeScale = Lerp(1, target, value)</c>; the goal flash uses the value as the volume weight.
    /// </summary>
    public sealed class GameFeelEnvelope
    {
        public float Attack;
        public float Hold;
        public float Release;

        float _time;
        float _startValue;

        public GameFeelEnvelope(float attack, float hold, float release)
        {
            Attack = attack;
            Hold = hold;
            Release = release;
        }

        public bool Active { get; private set; }

        /// <summary>Current value 0..1.</summary>
        public float Value { get; private set; }

        /// <summary>Real seconds since <see cref="Start"/>.</summary>
        public float Elapsed => _time;

        public float TotalDuration => MathF.Max(0f, Attack) + MathF.Max(0f, Hold) + MathF.Max(0f, Release);

        public void Start()
        {
            _startValue = Active ? Value : 0f;
            _time = 0f;
            Active = true;
            Value = Evaluate(0f);
        }

        /// <summary>Ends the envelope at once (value 0).</summary>
        public void Stop()
        {
            Active = false;
            Value = 0f;
            _time = 0f;
        }

        /// <summary>Moves the envelope on by <paramref name="realDt"/> seconds and returns its value.</summary>
        public float Advance(float realDt)
        {
            if (!Active) return 0f;
            if (float.IsFinite(realDt) && realDt > 0f) _time += realDt;
            if (_time >= TotalDuration)
            {
                Stop();
                return 0f;
            }
            Value = Evaluate(_time);
            return Value;
        }

        /// <summary>Value at <paramref name="t"/> seconds after the start (smoothstep ramps).</summary>
        public float Evaluate(float t)
        {
            float a = MathF.Max(0f, Attack), h = MathF.Max(0f, Hold), r = MathF.Max(0f, Release);
            if (t < 0f) return _startValue;
            if (t < a) return _startValue + (1f - _startValue) * GameFeelMath.Smooth01(t / a);
            if (t < a + h) return 1f;
            if (r > 0f && t < a + h + r) return 1f - GameFeelMath.Smooth01((t - a - h) / r);
            return 0f;
        }
    }
}
