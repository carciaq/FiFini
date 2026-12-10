using System;
using System.Numerics;

namespace Fifini.Core.Game
{
    /// <summary>
    /// G2a: turns a mouse swipe into a <see cref="ShotIntent"/>. All lengths are in screen heights (the unit of
    /// <see cref="SwipeSample.Screen"/>), times in seconds. Deterministic and resolution independent.
    /// <list type="bullet">
    /// <item><b>Aim</b>: angle of the chord (first → last sample) from screen-up, mapped onto the pitch with
    /// <see cref="ShotContext.AimForward"/> (screen up) and <see cref="ShotContext.ScreenRight"/> (screen right).</item>
    /// <item><b>Power</b>: blend of the drawn path length and the mean drag speed (path length / duration).</item>
    /// <item><b>Curve</b>: signed bulge of the path away from its chord (sagitta / chord length, from the enclosed
    /// area). A path bulging to the LEFT of its chord ends hooking right, like the flight of a ball that curls
    /// right, so it gives a positive curve (the kicker's right).</item>
    /// <item><b>Lift</b>: how far the swipe travels up the screen (vertical chord component).</item>
    /// </list>
    /// Tunables are public fields (defaults tested in <c>GameShotMapperTests</c>).
    /// </summary>
    public sealed class SwipeShotMapper : IShotMapper
    {
        /// <summary>Path length (screen heights) that gives no length contribution to power.</summary>
        public float MinLength = 0.08f;
        /// <summary>Path length (screen heights) that gives the full length contribution.</summary>
        public float FullLength = 0.6f;

        /// <summary>Mean drag speed (screen heights / s) that gives no speed contribution to power.</summary>
        public float MinSpeed = 0.6f;
        /// <summary>Mean drag speed (screen heights / s) that gives the full speed contribution.</summary>
        public float FullSpeed = 3.5f;

        /// <summary>Share of power from the path length; the rest comes from the drag speed (0..1).</summary>
        public float LengthWeight = 0.35f;

        /// <summary>Durations below this (s) are treated as this, so a one-frame swipe does not give infinite speed.</summary>
        public float MinDuration = 0.05f;

        /// <summary>Largest aim angle either side of <see cref="ShotContext.AimForward"/>, degrees.</summary>
        public float MaxAimAngleDegrees = 40f;

        /// <summary>Multiplier on the screen chord angle (1 = the ball goes where the swipe points).</summary>
        public float AimSensitivity = 1f;

        /// <summary>Bulge (sagitta / chord length) that gives |Curve| = 1.</summary>
        public float FullCurveBulge = 0.2f;

        /// <summary>Bulge under which the swipe counts as straight (hand jitter), as a fraction of <see cref="FullCurveBulge"/>.</summary>
        public float CurveDeadZone = 0.05f;

        /// <summary>Upward chord (screen heights) that gives Lift = 0.</summary>
        public float LiftStart = 0.1f;
        /// <summary>Upward chord (screen heights) that gives Lift = 1.</summary>
        public float LiftFull = 0.6f;

        /// <summary>Chord length (screen heights) under which a swipe is a tap: <see cref="IsShot"/> is false.</summary>
        public float MinChord = 0.03f;

        /// <summary>True if the swipe is long enough to count as a shot (otherwise the runtime should ignore it).</summary>
        public bool IsShot(ShotSwipe swipe) => swipe != null && swipe.Count >= 2 && swipe.Chord.Length() >= MinChord;

        public ShotIntent Map(ShotSwipe swipe, ShotContext context)
        {
            Vector3 forward = Flat(context.AimForward, -Vector3.UnitZ);
            // Default right as in ShotContext.BehindBall: (forward.Z, 0, −forward.X).
            Vector3 right = Flat(context.ScreenRight, new Vector3(forward.Z, 0f, -forward.X));

            if (swipe == null || swipe.Count < 2)
                return new ShotIntent { Direction = forward }.Clamped(forward);

            Vector2 chord = swipe.Chord;
            float chordLength = chord.Length();
            float pathLength = swipe.PathLength;

            // Aim: angle of the chord measured from screen-up, positive to the right.
            float angle = 0f;
            if (chordLength > 1e-6f)
                angle = MathF.Atan2(chord.X, chord.Y) * AimSensitivity;
            float maxAim = MaxAimAngleDegrees * MathF.PI / 180f;
            angle = System.Math.Clamp(angle, -maxAim, maxAim);
            Vector3 direction = forward * MathF.Cos(angle) + right * MathF.Sin(angle);

            // Power: path length and mean speed.
            float duration = MathF.Max(swipe.Duration, MinDuration);
            float speed = pathLength / duration;
            float lengthTerm = Ramp(pathLength, MinLength, FullLength);
            float speedTerm = Ramp(speed, MinSpeed, FullSpeed);
            float w = System.Math.Clamp(LengthWeight, 0f, 1f);
            float power = w * lengthTerm + (1f - w) * speedTerm;

            // Curve: signed bulge, positive when the path bulges to the left of the chord.
            float bulge = SignedBulge(swipe);
            float curve = FullCurveBulge > 1e-6f ? bulge / FullCurveBulge : 0f;
            float dead = System.Math.Clamp(CurveDeadZone, 0f, 0.9f);
            float mag = MathF.Abs(curve);
            curve = mag <= dead ? 0f : MathF.Sign(curve) * MathF.Min(1f, (mag - dead) / (1f - dead));

            // Lift: upward travel on screen.
            float lift = Ramp(chord.Y, LiftStart, LiftFull);

            return new ShotIntent { Direction = direction, Power = power, Curve = curve, Lift = lift }.Clamped(forward);
        }

        /// <summary>
        /// Signed bulge of the path from its chord: 1.5 · area / chord² (the sagitta ratio s/L of a circular-ish arc,
        /// whose area is ≈ ⅔ s L). Positive when the path lies to the LEFT of the chord (seen in screen space, +Y up).
        /// 0 for fewer than 3 samples or a zero chord. Exactly odd under a horizontal mirror of the samples.
        /// </summary>
        public static float SignedBulge(ShotSwipe swipe)
        {
            if (swipe == null || swipe.Count < 3) return 0f;
            var s = swipe.Samples;
            Vector2 p0 = s[0].Screen;
            Vector2 chord = s[s.Count - 1].Screen - p0;
            float chordSq = chord.LengthSquared();
            if (!(chordSq > 1e-10f)) return 0f;

            // Shoelace area of the polygon path + closing chord, relative to p0 (counter-clockwise = positive).
            // A path to the left of an upward chord runs clockwise, so the sign is flipped.
            double twiceArea = 0.0;
            for (int i = 1; i < s.Count - 1; i++)
            {
                Vector2 a = s[i].Screen - p0, b = s[i + 1].Screen - p0;
                twiceArea += (double)a.X * b.Y - (double)a.Y * b.X;
            }
            float area = (float)(-0.5 * twiceArea);
            float bulge = 1.5f * area / chordSq;
            return float.IsFinite(bulge) ? bulge : 0f;
        }

        static float Ramp(float x, float from, float to)
        {
            if (!float.IsFinite(x)) return 0f;
            if (!(to > from)) return x >= to ? 1f : 0f;
            return System.Math.Clamp((x - from) / (to - from), 0f, 1f);
        }

        static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            var f = new Vector3(v.X, 0f, v.Z);
            float len = f.Length();
            if (len > 1e-6f && float.IsFinite(len)) return f / len;
            f = new Vector3(fallback.X, 0f, fallback.Z);
            len = f.Length();
            return len > 1e-6f && float.IsFinite(len) ? f / len : -Vector3.UnitZ;
        }
    }
}
