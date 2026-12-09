using System;
using System.Numerics;

namespace Fifini.Core.Player
{
    /// <summary>
    /// What a kick animation does in space and time, measured in the clip's own frame: the character root at the
    /// first frame is the origin, facing +Z, Y up, metres (Unity axes). Used by <see cref="KickApproachPlanner"/> to
    /// place the character so that the kicking foot meets the ball, and by the foot IK to know when contact happens.
    ///
    /// Defaults come from the imported Mixamo clips (sampled offline, see <see cref="Penalty"/> etc.); the editor tool
    /// re-detects <see cref="ContactTime"/> from the foot bone and the runtime refines <see cref="ContactPoint"/> after
    /// every kick (self-calibration), so small differences between the import and these numbers disappear.
    /// </summary>
    public sealed class KickClipProfile
    {
        public string Name = "Kick";

        /// <summary>Clip length at speed 1, s.</summary>
        public float Duration = 1.3f;

        /// <summary>Normalized time (0..1) at which the foot meets the ball.</summary>
        public float ContactTime = 0.3f;

        /// <summary>Instep (middle of ankle and toe) at contact, clip frame.</summary>
        public Vector3 ContactPoint = new Vector3(0f, 0.15f, 1.4f);

        /// <summary>Ankle of the supporting (planted) foot at contact, clip frame.</summary>
        public Vector3 PlantFoot = new Vector3(-0.1f, 0.1f, 1.45f);

        /// <summary>Character root (body centre projected on the ground) at contact, clip frame.</summary>
        public Vector3 RootAtContact = new Vector3(0f, 0f, 1.3f);

        /// <summary>The kicking foot is the right one (all imported kicks are right-footed).</summary>
        public bool RightFooted = true;

        /// <summary>Seconds before contact at which the supporting foot lands.</summary>
        public float PlantLeadTime = 0.15f;

        /// <summary>Contact time in seconds from the start of the clip (speed 1).</summary>
        public float ContactSeconds => Duration * ContactTime;

        /// <summary>+1 for a right-footed kick, −1 for a left-footed one.</summary>
        public float FootSign => RightFooted ? 1f : -1f;

        /// <summary>
        /// Horizontal direction in which the clip carries the character toward the ball (clip frame). Clips that barely
        /// move (a standing pass) run along +Z.
        /// </summary>
        public Vector3 RunDirection
        {
            get
            {
                var flat = new Vector3(RootAtContact.X, 0f, RootAtContact.Z);
                return flat.LengthSquared() > 0.25f ? Vector3.Normalize(flat) : Vector3.UnitZ;
            }
        }

        public KickClipProfile Clone() => (KickClipProfile)MemberwiseClone();

        /// <summary>
        /// Blends <see cref="ContactPoint"/> toward a measured instep position (clip frame). <paramref name="rate"/> 1 =
        /// replace. Ignores measurements that are clearly wrong (more than 1.5 m away).
        /// </summary>
        public bool Calibrate(Vector3 measuredContactPoint, float rate)
        {
            if (!float.IsFinite(measuredContactPoint.X) || !float.IsFinite(measuredContactPoint.Y) ||
                !float.IsFinite(measuredContactPoint.Z)) return false;
            if (Vector3.Distance(measuredContactPoint, ContactPoint) > 1.5f) return false;
            ContactPoint = Vector3.Lerp(ContactPoint, measuredContactPoint, System.Math.Clamp(rate, 0f, 1f));
            return true;
        }

        // ---- defaults measured from the imported clips (FBX sampled at 60 Hz, X mirrored to Unity axes, cm → m) ----

        /// <summary>SoccerPenaltyKick: angled run inside the clip, right instep.</summary>
        public static KickClipProfile Penalty() => new KickClipProfile
        {
            Name = "Penalty", Duration = 1.5f, ContactTime = 0.478f,
            ContactPoint = new Vector3(0.777f, 0.107f, 1.866f),
            PlantFoot = new Vector3(0.552f, 0.104f, 2.031f),
            RootAtContact = new Vector3(0.48f, 0f, 1.849f),
            PlantLeadTime = 0.15f,
        };

        /// <summary>StrikeFowardJog: instep strike from a jog (free kicks, corners).</summary>
        public static KickClipProfile InstepStrike() => new KickClipProfile
        {
            Name = "Instep strike", Duration = 1.3f, ContactTime = 0.308f,
            ContactPoint = new Vector3(0.066f, 0.164f, 1.435f),
            PlantFoot = new Vector3(-0.055f, 0.099f, 1.454f),
            RootAtContact = new Vector3(-0.147f, 0f, 1.273f),
            PlantLeadTime = 0.13f,
        };

        /// <summary>SoccerPass: standing side-foot pass (no root motion).</summary>
        public static KickClipProfile SidePass() => new KickClipProfile
        {
            Name = "Side-foot pass", Duration = 1.6f, ContactTime = 0.26f,
            ContactPoint = new Vector3(0.014f, 0.189f, 0.057f),
            PlantFoot = new Vector3(-0.187f, 0.087f, 0.295f),
            RootAtContact = new Vector3(-0.181f, 0f, 0.215f),
            PlantLeadTime = 0.2f,
        };
    }

    /// <summary>Yaw helpers in the project's convention: yaw 0 faces +Z, positive yaw turns toward +X (Unity's
    /// <c>Quaternion.Euler(0, yaw°, 0)</c>).</summary>
    public static class Yaw
    {
        /// <summary>Unit horizontal forward for a yaw in radians: (sin, 0, cos).</summary>
        public static Vector3 Forward(float yaw) => new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));

        /// <summary>Unit horizontal right for a yaw in radians: (cos, 0, −sin).</summary>
        public static Vector3 Right(float yaw) => new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));

        /// <summary>Yaw (radians) of a horizontal direction; 0 for a zero vector.</summary>
        public static float Of(Vector3 direction) =>
            direction.X * direction.X + direction.Z * direction.Z < 1e-12f ? 0f : MathF.Atan2(direction.X, direction.Z);

        /// <summary>Rotates a vector about +Y by <paramref name="yaw"/> radians (clip frame → world).</summary>
        public static Vector3 Rotate(float yaw, Vector3 v)
        {
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            return new Vector3(v.X * c + v.Z * s, v.Y, -v.X * s + v.Z * c);
        }

        /// <summary>Inverse of <see cref="Rotate"/> (world → clip frame).</summary>
        public static Vector3 InverseRotate(float yaw, Vector3 v) => Rotate(-yaw, v);

        /// <summary>Right-hand horizontal perpendicular of a direction: (z, 0, −x).</summary>
        public static Vector3 RightOf(Vector3 direction) => new Vector3(direction.Z, 0f, -direction.X);

        /// <summary>Wraps an angle to (−π, π].</summary>
        public static float Wrap(float angle)
        {
            const float twoPi = 2f * MathF.PI;
            angle %= twoPi;
            if (angle > MathF.PI) angle -= twoPi;
            if (angle <= -MathF.PI) angle += twoPi;
            return angle;
        }

        public static Vector3 Flat(Vector3 v) => new Vector3(v.X, 0f, v.Z);

        public static Vector3 FlatNormalized(Vector3 v, Vector3 fallback)
        {
            var f = Flat(v);
            return f.LengthSquared() > 1e-10f ? Vector3.Normalize(f) : fallback;
        }
    }
}
