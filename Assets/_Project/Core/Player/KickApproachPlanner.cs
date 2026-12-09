using System;
using System.Collections.Generic;
using System.Numerics;

namespace Fifini.Core.Player
{
    /// <summary>
    /// Horizontal cubic Bézier run-up path with an arc-length table, so a character can be advanced by a distance
    /// (root-motion speed × dt) and still end exactly on the last point with the last tangent.
    /// </summary>
    public sealed class ApproachPath
    {
        public readonly Vector3 P0, P1, P2, P3;
        readonly float[] _lengths;   // cumulative arc length at each table sample
        const int Samples = 96;

        public ApproachPath(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            P0 = Yaw.Flat(p0); P1 = Yaw.Flat(p1); P2 = Yaw.Flat(p2); P3 = Yaw.Flat(p3);
            _lengths = new float[Samples + 1];
            Vector3 prev = P0;
            for (int i = 1; i <= Samples; i++)
            {
                Vector3 p = Bezier(i / (float)Samples);
                _lengths[i] = _lengths[i - 1] + Vector3.Distance(prev, p);
                prev = p;
            }
        }

        /// <summary>Total length, m.</summary>
        public float Length => _lengths[Samples];

        public Vector3 Start => P0;
        public Vector3 End => P3;

        /// <summary>Point on the Bézier at parameter t ∈ [0, 1] (not arc length).</summary>
        public Vector3 Bezier(float t)
        {
            float u = 1f - t;
            return u * u * u * P0 + 3f * u * u * t * P1 + 3f * u * t * t * P2 + t * t * t * P3;
        }

        /// <summary>Derivative of the Bézier at parameter t.</summary>
        public Vector3 BezierDerivative(float t)
        {
            float u = 1f - t;
            return 3f * u * u * (P1 - P0) + 6f * u * t * (P2 - P1) + 3f * t * t * (P3 - P2);
        }

        /// <summary>Bézier parameter at arc length <paramref name="s"/> (clamped to the path).</summary>
        public float ParameterAt(float s)
        {
            if (s <= 0f) return 0f;
            if (s >= Length) return 1f;
            int lo = 0, hi = Samples;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_lengths[mid] < s) lo = mid; else hi = mid;
            }
            float seg = _lengths[hi] - _lengths[lo];
            float f = seg > 1e-9f ? (s - _lengths[lo]) / seg : 0f;
            return (lo + f) / Samples;
        }

        /// <summary>Point at arc length <paramref name="s"/>.</summary>
        public Vector3 PointAt(float s) => Bezier(ParameterAt(s));

        /// <summary>Unit horizontal tangent at arc length <paramref name="s"/>.</summary>
        public Vector3 TangentAt(float s)
        {
            float t = ParameterAt(s);
            var d = BezierDerivative(t);
            if (d.LengthSquared() < 1e-10f) d = P3 - P0;
            return Yaw.FlatNormalized(d, Vector3.UnitZ);
        }

        /// <summary>Samples the path (for debug lines).</summary>
        public void Sample(List<Vector3> into, int count)
        {
            count = System.Math.Max(2, count);
            for (int i = 0; i < count; i++) into.Add(PointAt(Length * i / (count - 1)));
        }

        /// <summary>Straight path from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public static ApproachPath Line(Vector3 a, Vector3 b) =>
            new ApproachPath(a, Vector3.Lerp(a, b, 1f / 3f), Vector3.Lerp(a, b, 2f / 3f), b);
    }

    /// <summary>Tunables of the run-up (normally the defaults; the UI may change them).</summary>
    public sealed class KickApproachSettings
    {
        /// <summary>Angle between the shot direction and the run-up for a shot without curve, degrees.</summary>
        public float BaseAngleDegrees = 25f;
        /// <summary>Extra angle for a fully curled shot (|side spin| = <see cref="ReferenceSpin"/>), degrees.
        /// Curling the ball with the inside of the kicking foot widens the run-up; the outside narrows it.</summary>
        public float CurveGainDegrees = 20f;
        /// <summary>Side spin (rad/s) that counts as "fully curled".</summary>
        public float ReferenceSpin = 40f;
        public float MinAngleDegrees = 5f;
        public float MaxAngleDegrees = 50f;
        /// <summary>How much the run-up turns along the way (arc), degrees.</summary>
        public float ArcDegrees = 20f;
        /// <summary>Distance run before the kick animation starts, m.</summary>
        public float RunUpDistance = 4f;
        /// <summary>Ball centre ahead of the instep at contact, along the run, m.</summary>
        public float BallOffset = 0.09f;
        /// <summary>Supporting foot beside the ball, m (centre of ball to ankle, sideways).</summary>
        public float PlantSideOffset = 0.25f;
        /// <summary>Supporting foot behind the ball centre along the shot, m.</summary>
        public float PlantBackOffset = 0.05f;

        public KickApproachSettings Clone() => (KickApproachSettings)MemberwiseClone();
    }

    /// <summary>Everything the character needs to run up and kick.</summary>
    public sealed class KickPlan
    {
        /// <summary>Unit horizontal direction from the ball to the target.</summary>
        public Vector3 ShotDirection;
        /// <summary>Angle between the shot direction and the run heading, degrees (≥ 0).</summary>
        public float ApproachAngleDegrees;
        /// <summary>Unit horizontal direction of the run at the moment the kick animation starts.</summary>
        public Vector3 RunHeading;
        /// <summary>Root position and yaw (radians) at which the kick clip must start.</summary>
        public Vector3 KickStartPosition;
        public float KickStartYaw;
        /// <summary>Where the run-up starts and the facing there (yaw, radians).</summary>
        public Vector3 ApproachStart;
        public float ApproachStartYaw;
        public ApproachPath Path;
        /// <summary>Where the instep must be at contact (world).</summary>
        public Vector3 ContactPoint;
        /// <summary>Where the supporting ankle should land (world, y = 0).</summary>
        public Vector3 PlantPoint;
        /// <summary>Root position at contact predicted from the profile (world).</summary>
        public Vector3 RootAtContact;

        /// <summary>Clip-frame point → world for the kick (root at <see cref="KickStartPosition"/>, yaw <see cref="KickStartYaw"/>).</summary>
        public Vector3 ClipToWorld(Vector3 clipPoint) => KickStartPosition + Yaw.Rotate(KickStartYaw, clipPoint);

        /// <summary>World → clip frame of the kick.</summary>
        public Vector3 WorldToClip(Vector3 world) => Yaw.InverseRotate(KickStartYaw, world - KickStartPosition);
    }

    /// <summary>
    /// Plans a kick: the run-up angle from the requested curve, where the kick animation must start so that the
    /// kicking foot ends at the ball, and an arced run-up path that arrives there with the right heading.
    ///
    /// Geometry (all horizontal): <c>d</c> = shot direction, <c>r</c> = right of <c>d</c>, <c>s</c> = foot sign
    /// (+1 right foot). The run heading is <c>h = cos(a)·d + s·sin(a)·r</c>: a right-footer comes from the left of the
    /// ball and runs toward its right. The kick clip starts at yaw <c>yaw(h) − yaw(clip run direction)</c> so its own
    /// run lines up with <c>h</c>, and at <c>ball − R·(contactPoint + runDir·ballOffset)</c> so its instep reaches the ball.
    /// </summary>
    public static class KickApproachPlanner
    {
        /// <summary>
        /// Run-up angle in degrees for a curve request. Side spin follows the ball solver's convention (ω along +Y,
        /// positive = the ball bends to the kicker's right). An inside-of-the-foot curl (negative for a right-footer)
        /// needs a wider angle.
        /// </summary>
        public static float ApproachAngle(float sideSpin, float footSign, KickApproachSettings s)
        {
            float refSpin = MathF.Max(1e-3f, s.ReferenceSpin);
            float curl = System.Math.Clamp(-sideSpin * footSign / refSpin, -1f, 1f);
            return System.Math.Clamp(s.BaseAngleDegrees + s.CurveGainDegrees * curl, s.MinAngleDegrees, s.MaxAngleDegrees);
        }

        /// <summary>
        /// Plans the kick. If <paramref name="startPosition"/> is given the run-up starts there with the facing
        /// <paramref name="startForward"/> (e.g. where the set-piece director placed the player); otherwise the
        /// planner chooses the start <see cref="KickApproachSettings.RunUpDistance"/> back along an arc.
        /// </summary>
        public static KickPlan Plan(Vector3 ball, Vector3 target, float sideSpin, KickClipProfile profile,
                                    KickApproachSettings settings, Vector3? startPosition = null,
                                    Vector3? startForward = null)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (settings == null) settings = new KickApproachSettings();
            float sign = profile.FootSign;

            var plan = new KickPlan();
            plan.ShotDirection = Yaw.FlatNormalized(target - ball, Vector3.UnitZ * -1f);
            Vector3 right = Yaw.RightOf(plan.ShotDirection);
            plan.ApproachAngleDegrees = ApproachAngle(sideSpin, sign, settings);
            float a = plan.ApproachAngleDegrees * MathF.PI / 180f;
            plan.RunHeading = Vector3.Normalize(MathF.Cos(a) * plan.ShotDirection + sign * MathF.Sin(a) * right);

            // Kick clip placement.
            Vector3 runDirClip = profile.RunDirection;
            plan.KickStartYaw = Yaw.Wrap(Yaw.Of(plan.RunHeading) - Yaw.Of(runDirClip));
            Vector3 instepToBall = Yaw.Flat(profile.ContactPoint) + runDirClip * settings.BallOffset;
            Vector3 ballFlat = Yaw.Flat(ball);
            plan.KickStartPosition = ballFlat - Yaw.Rotate(plan.KickStartYaw, instepToBall);
            plan.RootAtContact = plan.ClipToWorld(Yaw.Flat(profile.RootAtContact));

            // Contact and plant targets.
            plan.ContactPoint = ball - plan.ShotDirection * settings.BallOffset;
            Vector3 left = -right * sign; // the supporting foot is on the other side of the kicking foot
            plan.PlantPoint = ballFlat - plan.ShotDirection * settings.PlantBackOffset + left * settings.PlantSideOffset;

            // Run-up path, ending at the kick start with the run heading.
            Vector3 end = plan.KickStartPosition;
            Vector3 endTangent = Yaw.Rotate(plan.KickStartYaw, runDirClip);
            float arc = settings.ArcDegrees * MathF.PI / 180f;
            Vector3 start, startTangent;
            if (startPosition.HasValue)
            {
                start = Yaw.Flat(startPosition.Value);
                Vector3 chord = end - start;
                startTangent = startForward.HasValue
                    ? Yaw.FlatNormalized(startForward.Value, Yaw.FlatNormalized(chord, endTangent))
                    : Yaw.FlatNormalized(chord, endTangent);
            }
            else
            {
                // Circular-arc-like: the chord sits halfway between the start and end tangents.
                float endYaw = Yaw.Of(endTangent);
                Vector3 chordDir = Yaw.Forward(endYaw - sign * arc * 0.5f);
                start = end - chordDir * MathF.Max(0f, settings.RunUpDistance);
                startTangent = Yaw.Forward(endYaw - sign * arc);
            }

            float length = Vector3.Distance(start, end);
            if (length < 0.05f)
            {
                plan.Path = ApproachPath.Line(start, end);
            }
            else
            {
                float handle = length / 3f;
                // A start facing away from the kick start would loop: point the handle at the end instead.
                if (Vector3.Dot(startTangent, end - start) < 0f) startTangent = Vector3.Normalize(end - start);
                plan.Path = new ApproachPath(start, start + startTangent * handle, end - endTangent * handle, end);
            }
            plan.ApproachStart = start;
            plan.ApproachStartYaw = Yaw.Of(startTangent);
            return plan;
        }
    }

    /// <summary>Timing helpers shared by the kicker and whoever reacts to it (goalkeeper, cameras).</summary>
    public static class KickTiming
    {
        /// <summary>Seconds from the start of the kick clip to contact at animator speed <paramref name="speed"/>.</summary>
        public static float ClipToContact(KickClipProfile profile, float speed = 1f) =>
            profile.ContactSeconds / MathF.Max(1e-3f, speed);

        /// <summary>Seconds of run-up for a path at a given run speed (m/s).</summary>
        public static float RunUp(float pathLength, float runSpeed) => pathLength / MathF.Max(0.1f, runSpeed);

        /// <summary>Estimated seconds from the start of the run-up to the foot contact.</summary>
        public static float StartToContact(float pathLength, float runSpeed, KickClipProfile profile, float speed = 1f) =>
            RunUp(pathLength, runSpeed) + ClipToContact(profile, speed);

        /// <summary>
        /// Weight of an IK goal around an instant: 1 at <paramref name="t"/> = <paramref name="center"/>, smoothly 0 at
        /// ± <paramref name="halfWidth"/> (cosine bell).
        /// </summary>
        public static float Bell(float t, float center, float halfWidth)
        {
            if (halfWidth <= 0f) return t == center ? 1f : 0f;
            float x = MathF.Abs(t - center) / halfWidth;
            return x >= 1f ? 0f : 0.5f + 0.5f * MathF.Cos(x * MathF.PI);
        }

        /// <summary>Trapezoid weight: ramps 0→1 over [a, b], holds over [b, c], ramps 1→0 over [c, d].</summary>
        public static float Window(float t, float a, float b, float c, float d)
        {
            if (t <= a || t >= d) return 0f;
            if (t < b) return Smooth((t - a) / MathF.Max(1e-5f, b - a));
            if (t <= c) return 1f;
            return Smooth((d - t) / MathF.Max(1e-5f, d - c));
        }

        static float Smooth(float x)
        {
            x = System.Math.Clamp(x, 0f, 1f);
            return x * x * (3f - 2f * x);
        }
    }

    /// <summary>
    /// Finds the frame at which a kicking foot meets the ball from sampled foot positions: the peak foot speed
    /// among samples whose height is below <c>maxHeight</c> (the foot is fastest when it strikes, and it is near
    /// the ground). Positions may be relative to the character root (in-place sampling) or in world space.
    /// </summary>
    public static class FootContactDetector
    {
        /// <summary>
        /// Returns the normalized time (0..1) of the strike, or <paramref name="fallback"/> if the samples contain no
        /// low, fast foot. <paramref name="times"/> must be increasing; <paramref name="duration"/> is the clip length.
        /// </summary>
        public static float Detect(IReadOnlyList<float> times, IReadOnlyList<Vector3> foot, float duration,
                                   float maxHeight, float fallback, float minSpeed = 3f)
        {
            if (times == null || foot == null || times.Count != foot.Count || times.Count < 3 || duration <= 0f)
                return fallback;
            int best = -1;
            float bestSpeed = minSpeed;
            for (int i = 1; i < times.Count - 1; i++)
            {
                if (foot[i].Y > maxHeight) continue;
                float dt = times[i + 1] - times[i - 1];
                if (dt <= 0f) continue;
                float speed = Vector3.Distance(foot[i + 1], foot[i - 1]) / dt;
                if (speed > bestSpeed)
                {
                    bestSpeed = speed;
                    best = i;
                }
            }
            if (best < 0) return fallback;
            return System.Math.Clamp(times[best] / duration, 0f, 1f);
        }
    }
}
