using System;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>
    /// A camera placement for the game cameras (G2d): where the camera is, the unit direction it looks along, a point
    /// on that line (handy as a look-at target) and its vertical field of view in degrees (Unity's FOV convention).
    /// </summary>
    public struct GameCameraPose
    {
        public Vector3 Position;
        /// <summary>Unit view direction.</summary>
        public Vector3 Forward;
        /// <summary>A point the camera looks at (on the line Position + t·Forward, t &gt; 0).</summary>
        public Vector3 LookPoint;
        /// <summary>Vertical field of view, degrees.</summary>
        public float VerticalFov;

        /// <summary>Pose at <paramref name="position"/> looking at <paramref name="lookPoint"/>.</summary>
        public static GameCameraPose LookingAt(Vector3 position, Vector3 lookPoint, float verticalFov)
        {
            Vector3 f = lookPoint - position;
            float len = f.Length();
            f = len > 1e-5f ? f / len : -Vector3.UnitZ;
            return new GameCameraPose { Position = position, Forward = f, LookPoint = lookPoint, VerticalFov = verticalFov };
        }
    }

    /// <summary>
    /// Box the game cameras must stay in (pitch coordinates): inside the advertising boards, in front of the stands.
    /// The runtime builds it from <c>StadiumLayout</c>; <see cref="Default"/> uses the same numbers.
    /// </summary>
    public sealed class GameCameraBounds
    {
        public float MinX, MaxX, MinY, MaxY, MinZ, MaxZ;

        public GameCameraBounds(float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
        {
            MinX = minX; MaxX = maxX; MinY = minY; MaxY = maxY; MinZ = minZ; MaxZ = maxZ;
        }

        /// <summary>
        /// Bounds for a stadium whose boards stand <paramref name="sideClearance"/> beyond the touchlines and
        /// <paramref name="endClearance"/> behind the goal line (pass the board offsets minus a safety margin).
        /// </summary>
        public static GameCameraBounds ForStadium(float sideClearance, float endClearance, float maxHeight = 30f, float maxZ = 105f)
        {
            float hw = PitchGeometry.PitchWidth * 0.5f + sideClearance;
            return new GameCameraBounds(-hw, hw, 0.3f, maxHeight, -endClearance, maxZ);
        }

        /// <summary>The generated stadium: boards 4.5 m beyond the touchlines and 5 m behind the goal line
        /// (<c>StadiumLayout.BoardOffsetSide/End</c>), minus 0.6 m.</summary>
        public static GameCameraBounds Default => ForStadium(3.9f, 4.4f);

        public bool Contains(Vector3 p, float epsilon = 1e-4f) =>
            p.X >= MinX - epsilon && p.X <= MaxX + epsilon &&
            p.Y >= MinY - epsilon && p.Y <= MaxY + epsilon &&
            p.Z >= MinZ - epsilon && p.Z <= MaxZ + epsilon;

        public Vector3 Clamp(Vector3 p) => new Vector3(
            System.Math.Clamp(p.X, MinX, MaxX), System.Math.Clamp(p.Y, MinY, MaxY), System.Math.Clamp(p.Z, MinZ, MaxZ));
    }

    /// <summary>Tunable numbers of the game cameras (defaults = the shipped values).</summary>
    public sealed class GameCameraSettings
    {
        // ---- Aim (behind the ball, static) ----
        /// <summary>Distance behind the ball along the goal → ball line, m.</summary>
        public float AimDistance = 3.2f;
        /// <summary>Camera height above the ground, m.</summary>
        public float AimHeight = 1.8f;
        /// <summary>Extra height when the ball is at a wide angle (0 for a central ball, full at the goal-line
        /// extension: corners), m. Shows more of the goal mouth from flat angles.</summary>
        public float AimWideHeightBoost = 0.6f;
        /// <summary>Sideways shift into the pitch at wide angles (keeps the corner flag pole off the ball), m.</summary>
        public float AimWideLateralOffset = 0.6f;
        /// <summary>The bounds clamp never brings the camera closer than this to the ball, m.</summary>
        public float AimMinDistance = 1.5f;
        public float AimVerticalFov = 45f;
        /// <summary>Wanted height of the ball on screen (0 = bottom, 1 = top): lower third.</summary>
        public float AimBallScreenY = 0.22f;
        /// <summary>The crossbar stays below this screen height.</summary>
        public float AimCrossbarScreenY = 0.9f;
        /// <summary>…but the ball never goes below this screen height.</summary>
        public float AimMinBallScreenY = 0.06f;

        // ---- Aim at a free kick (higher, so the goal and keeper show above the wall; can be moved sideways) ----
        /// <summary>Distance behind the ball, m.</summary>
        public float FreeKickAimDistance = 5.5f;
        /// <summary>The camera looks over this height at the wall (standing players + margin) down to the goal line, m.</summary>
        public float FreeKickSightHeight = 1.95f;
        public float FreeKickMinHeight = 2.4f, FreeKickMaxHeight = 5.5f;
        /// <summary>How far the camera can swing around the ball to each side, degrees.</summary>
        public float FreeKickMaxPan = 35f;

        // ---- Flight (follows the ball) ----
        /// <summary>Follow distance behind the ball along the shot axis, m (before smoothing lag).</summary>
        public float FlightDistance = 5.5f;
        /// <summary>Base height, m (above the wall players' heads when they jump).</summary>
        public float FlightHeight = 2.6f;
        /// <summary>Share of the ball's height the camera follows (low = no bobbing on bounces).</summary>
        public float FlightBallHeightFollow = 0.35f;
        /// <summary>0 = look at the ball, 1 = look at the goal centre.</summary>
        public float FlightGoalLookWeight = 0.3f;
        /// <summary>The flight camera never goes nearer the goal line than this (never into the net), m.</summary>
        public float FlightMinZ = 2.0f;
        public float FlightVerticalFov = 50f;

        // ---- Goal (behind the net, to the side the ball went in) ----
        /// <summary>Sideways distance from the post, m.</summary>
        public float GoalSideOffset = 2.6f;
        /// <summary>Distance behind the back of the net (at ground level), m.</summary>
        public float GoalBackOffset = 1.8f;
        public float GoalHeight = 1.9f;
        public float GoalVerticalFov = 50f;

        // ---- Overview (menu, level intro / end, game over) ----
        public Vector3 OverviewLookPoint = new Vector3(0f, 1.5f, 4f);
        public float OverviewRadius = 24f;
        public float OverviewHeight = 8f;
        /// <summary>Orbit swing to each side, degrees.</summary>
        public float OverviewSwing = 20f;
        /// <summary>Seconds for one full swing left → right → left.</summary>
        public float OverviewPeriod = 40f;
        public float OverviewVerticalFov = 40f;

        public float BallRadius = 0.11f;
    }

    /// <summary>
    /// Pure camera math of the game cameras (G2d), engine independent. The runtime <c>GameCameraDirector</c> applies
    /// the poses to Cinemachine cameras.
    /// <para>Aim: on the extension of the goal-centre → ball line, behind the ball, looking along that line (so the
    /// camera's flattened forward equals <see cref="ShotContext.BehindBall"/>'s <c>AimForward</c>), pitched so the
    /// ball sits in the lower third and the whole goal mouth is in frame. The bounds clamp shortens the distance
    /// (and raises the camera) instead of leaving the line.</para>
    /// </summary>
    public static class GameCameraFraming
    {
        /// <summary>Centre of the goal mouth (between the posts, half crossbar height).</summary>
        public static Vector3 GoalCentre => new Vector3(0f, PitchGeometry.GoalHeight * 0.5f, 0f);

        /// <summary>Unit ground direction from the ball toward the goal centre (−Z if the ball is on the goal centre).</summary>
        public static Vector3 AimAxis(Vector3 ball)
        {
            var f = new Vector3(-ball.X, 0f, -ball.Z);
            float len = f.Length();
            return len > 1e-5f ? f / len : -Vector3.UnitZ;
        }

        /// <summary>0 for a ball straight in front of the goal, 1 for a ball on the goal-line extension (corner).</summary>
        public static float WideFactor(Vector3 ball)
        {
            float len = MathF.Sqrt(ball.X * ball.X + ball.Z * ball.Z);
            if (len < 1e-5f) return 0f;
            return 1f - System.Math.Clamp(ball.Z / len, 0f, 1f);
        }

        /// <summary>The static aim camera for a ball at <paramref name="ball"/> (ground position or centre).</summary>
        public static GameCameraPose AimPose(Vector3 ball, GameCameraSettings s = null, GameCameraBounds bounds = null)
        {
            s ??= new GameCameraSettings();
            bounds ??= GameCameraBounds.Default;

            var ballCentre = new Vector3(ball.X, MathF.Max(ball.Y, s.BallRadius), ball.Z);
            Vector3 d = AimAxis(ball);
            float wide = WideFactor(ball);

            // Sideways shift into the pitch (+Z side of the line) at wide angles.
            var lateral = new Vector3(d.Z, 0f, -d.X);
            if (lateral.Z < 0f) lateral = -lateral;
            var groundBall = new Vector3(ball.X, 0f, ball.Z);
            Vector3 basePoint = groundBall + lateral * (wide * s.AimWideLateralOffset);
            basePoint.X = System.Math.Clamp(basePoint.X, bounds.MinX, bounds.MaxX);
            basePoint.Z = System.Math.Clamp(basePoint.Z, bounds.MinZ, bounds.MaxZ);

            float height = s.AimHeight + wide * s.AimWideHeightBoost;
            float maxBack = MaxTravel(basePoint, -d, bounds);
            float dist = MathF.Min(s.AimDistance, maxBack);
            if (dist < s.AimDistance)
            {
                dist = MathF.Max(dist, MathF.Min(s.AimMinDistance, maxBack));
                height += (s.AimDistance - dist) * 0.5f; // nearer → higher, so the goal stays visible over the ball
            }
            dist = MathF.Max(dist, 0f);

            Vector3 pos = basePoint - d * dist;
            pos.Y = height;
            pos = bounds.Clamp(pos);

            return AimFrom(pos, d, ballCentre, s);
        }

        /// <summary>
        /// The aim camera of a free kick: high enough to see the goal down to the goal line over the wall, swung around the
        /// ball by <paramref name="panDegrees"/> (+ = to the kicker's right, limited to
        /// <see cref="GameCameraSettings.FreeKickMaxPan"/>). It looks between the ball and the goal centre, so both stay in
        /// frame.
        /// </summary>
        public static GameCameraPose FreeKickAimPose(Vector3 ball, float panDegrees, GameCameraSettings s = null, GameCameraBounds bounds = null)
        {
            s ??= new GameCameraSettings();
            bounds ??= GameCameraBounds.Default;
            if (!float.IsFinite(panDegrees)) panDegrees = 0f;
            float pan = System.Math.Clamp(panDegrees, -s.FreeKickMaxPan, s.FreeKickMaxPan) * (MathF.PI / 180f);

            var ballCentre = new Vector3(ball.X, MathF.Max(ball.Y, s.BallRadius), ball.Z);
            Vector3 d = AimAxis(ball);
            var right = new Vector3(d.Z, 0f, -d.X);
            Vector3 pos = new Vector3(ball.X, 0f, ball.Z) + (right * MathF.Sin(pan) - d * MathF.Cos(pan)) * s.FreeKickAimDistance;

            // Line of sight from the camera over the wall to the foot of the goal.
            float toGoal = new Vector2(ball.X, ball.Z).Length(), behindWall = MathF.Max(1f, toGoal - PitchGeometry.WallDistance);
            pos.Y = System.Math.Clamp(s.FreeKickSightHeight * (s.FreeKickAimDistance + toGoal) / behindWall,
                                      s.FreeKickMinHeight, s.FreeKickMaxHeight);
            pos = bounds.Clamp(pos);

            Vector3 toBall = ballCentre - pos, toCentre = -pos;
            toBall.Y = 0f;
            toCentre.Y = 0f;
            Vector3 look = Vector3.Normalize(toBall) + Vector3.Normalize(toCentre);
            return AimFrom(pos, look.LengthSquared() > 1e-6f ? Vector3.Normalize(look) : d, ballCentre, s);
        }

        /// <summary>The aim camera of <paramref name="level"/>: <see cref="FreeKickAimPose"/> for free kicks (with the
        /// sideways swing), <see cref="AimPose"/> for the rest.</summary>
        public static GameCameraPose LevelAimPose(LevelDefinition level, Vector3 ball, float panDegrees = 0f,
                                                  GameCameraSettings s = null, GameCameraBounds bounds = null) =>
            level != null && level.Type == SetPieceType.FreeKick ? FreeKickAimPose(ball, panDegrees, s, bounds) : AimPose(ball, s, bounds);

        /// <summary>Pitches a camera at <paramref name="pos"/> looking along the ground direction <paramref name="d"/>: ball
        /// at AimBallScreenY, crossbar at most at AimCrossbarScreenY, ball never below AimMinBallScreenY.</summary>
        static GameCameraPose AimFrom(Vector3 pos, Vector3 d, Vector3 ballCentre, GameCameraSettings s)
        {
            float v = s.AimVerticalFov * (MathF.PI / 180f);
            float alongBall = MathF.Max(Vector3.Dot(ballCentre - pos, d), 0.05f);
            float alongGoal = MathF.Max(Vector3.Dot(-pos, d), alongBall + 0.1f);
            float ballAngle = MathF.Atan2(ballCentre.Y - pos.Y, alongBall);
            float barAngle = MathF.Atan2(PitchGeometry.GoalHeight - pos.Y, alongGoal);
            float pitch = MathF.Max(ballAngle + (0.5f - s.AimBallScreenY) * v, barAngle - (s.AimCrossbarScreenY - 0.5f) * v);
            pitch = MathF.Min(pitch, ballAngle + (0.5f - s.AimMinBallScreenY) * v);

            Vector3 forward = Vector3.Normalize(d * MathF.Cos(pitch) + Vector3.UnitY * MathF.Sin(pitch));
            return new GameCameraPose
            {
                Position = pos,
                Forward = forward,
                LookPoint = pos + forward * MathF.Max(alongGoal * 0.5f, 1f),
                VerticalFov = s.AimVerticalFov,
            };
        }

        /// <summary>
        /// Where the flight camera wants to be for a ball at <paramref name="ball"/> flying along
        /// <paramref name="axis"/> (ground direction of the shot, normally <see cref="AimAxis"/> of the kick point).
        /// The runtime smooths toward it. Never nearer the goal line than <see cref="GameCameraSettings.FlightMinZ"/>.
        /// </summary>
        public static GameCameraPose FlightPose(Vector3 ball, Vector3 axis, GameCameraSettings s = null, GameCameraBounds bounds = null)
        {
            s ??= new GameCameraSettings();
            bounds ??= GameCameraBounds.Default;
            axis.Y = 0f;
            float len = axis.Length();
            axis = len > 1e-5f ? axis / len : AimAxis(ball);

            Vector3 pos = ball - axis * s.FlightDistance;
            pos.Y = s.FlightHeight + s.FlightBallHeightFollow * MathF.Max(0f, ball.Y - s.BallRadius);
            pos.Z = MathF.Max(pos.Z, s.FlightMinZ);
            pos = bounds.Clamp(pos);
            if (pos.Z < s.FlightMinZ && bounds.MaxZ >= s.FlightMinZ) pos.Z = s.FlightMinZ;

            Vector3 look = Vector3.Lerp(ball, GoalCentre, System.Math.Clamp(s.FlightGoalLookWeight, 0f, 1f));
            return GameCameraPose.LookingAt(pos, look, s.FlightVerticalFov);
        }

        /// <summary>Behind-the-net camera on the side where the ball crossed the line (u, v as
        /// <see cref="PitchGeometry.GoalMouthPoint"/>), looking into the back of the net.</summary>
        public static GameCameraPose GoalPose(Vector2 goalMouthUv, GameCameraSettings s = null, GameCameraBounds bounds = null)
        {
            s ??= new GameCameraSettings();
            bounds ??= GameCameraBounds.Default;
            float u = float.IsFinite(goalMouthUv.X) ? System.Math.Clamp(goalMouthUv.X, 0f, 1f) : 0.5f;
            float v = float.IsFinite(goalMouthUv.Y) ? System.Math.Clamp(goalMouthUv.Y, 0f, 1f) : 0.5f;
            Vector3 entry = PitchGeometry.GoalMouthPoint(u, v, s.BallRadius);
            float side = u >= 0.5f ? 1f : -1f;

            var pos = new Vector3(side * (PitchGeometry.GoalWidth * 0.5f + s.GoalSideOffset), s.GoalHeight,
                -(PitchGeometry.GoalDepthBottom + s.GoalBackOffset));
            pos = bounds.Clamp(pos);
            var look = new Vector3(entry.X * 0.7f, System.Math.Clamp(entry.Y, 0.4f, 2f) * 0.85f, -PitchGeometry.GoalDepthBottom * 0.45f);
            return GameCameraPose.LookingAt(pos, look, s.GoalVerticalFov);
        }

        /// <summary>Slow swing around the goal end for menus and level cards; <paramref name="time"/> in seconds (real time).</summary>
        public static GameCameraPose OverviewPose(float time, GameCameraSettings s = null, GameCameraBounds bounds = null)
        {
            s ??= new GameCameraSettings();
            bounds ??= GameCameraBounds.Default;
            float period = MathF.Max(s.OverviewPeriod, 1f);
            if (!float.IsFinite(time)) time = 0f;
            float phase = (float)(2.0 * System.Math.PI * (time % period) / period);
            float a = s.OverviewSwing * (MathF.PI / 180f) * MathF.Sin(phase);
            Vector3 look = s.OverviewLookPoint;
            var pos = new Vector3(look.X + MathF.Sin(a) * s.OverviewRadius, s.OverviewHeight, look.Z + MathF.Cos(a) * s.OverviewRadius);
            pos = bounds.Clamp(pos);
            return GameCameraPose.LookingAt(pos, look, s.OverviewVerticalFov);
        }

        /// <summary>Horizontal field of view (degrees) for a vertical one and an aspect ratio (width / height).</summary>
        public static float HorizontalFov(float verticalFov, float aspect) =>
            2f * MathF.Atan(MathF.Tan(verticalFov * (MathF.PI / 360f)) * aspect) * (180f / MathF.PI);

        /// <summary>
        /// Viewport position of <paramref name="point"/> seen from <paramref name="pose"/> (camera roll-free, Y up):
        /// X, Y in 0..1 inside the frame (0, 0 = bottom-left), Z = depth along the view direction in metres.
        /// </summary>
        public static Vector3 ViewportPoint(GameCameraPose pose, Vector3 point, float aspect)
        {
            Vector3 f = Vector3.Normalize(pose.Forward);
            Vector3 right = Vector3.Cross(Vector3.UnitY, f); // Unity's convention (left-handed, Y up)
            float rl = right.Length();
            right = rl > 1e-5f ? right / rl : Vector3.UnitX;
            Vector3 up = Vector3.Cross(f, right);

            Vector3 rel = point - pose.Position;
            float z = Vector3.Dot(rel, f);
            if (z <= 1e-5f) return new Vector3(float.NaN, float.NaN, z);
            float tanV = MathF.Tan(pose.VerticalFov * (MathF.PI / 360f));
            float tanH = tanV * aspect;
            float x = Vector3.Dot(rel, right) / z / tanH;
            float y = Vector3.Dot(rel, up) / z / tanV;
            return new Vector3(0.5f + 0.5f * x, 0.5f + 0.5f * y, z);
        }

        /// <summary>True if <paramref name="point"/> is in front of the camera and inside the frame, with a
        /// <paramref name="margin"/> (fraction of the frame) kept free on every side.</summary>
        public static bool IsInView(GameCameraPose pose, Vector3 point, float aspect, float margin = 0f)
        {
            Vector3 vp = ViewportPoint(pose, point, aspect);
            return vp.Z > 0f && vp.X >= margin && vp.X <= 1f - margin && vp.Y >= margin && vp.Y <= 1f - margin;
        }

        /// <summary>How far one can travel from <paramref name="start"/> along unit <paramref name="dir"/> in the
        /// ground plane before leaving the X/Z extent of <paramref name="bounds"/>.</summary>
        static float MaxTravel(Vector3 start, Vector3 dir, GameCameraBounds bounds)
        {
            float t = float.MaxValue;
            if (dir.X > 1e-6f) t = MathF.Min(t, (bounds.MaxX - start.X) / dir.X);
            else if (dir.X < -1e-6f) t = MathF.Min(t, (bounds.MinX - start.X) / dir.X);
            if (dir.Z > 1e-6f) t = MathF.Min(t, (bounds.MaxZ - start.Z) / dir.Z);
            else if (dir.Z < -1e-6f) t = MathF.Min(t, (bounds.MinZ - start.Z) / dir.Z);
            return MathF.Max(t, 0f);
        }
    }
}
