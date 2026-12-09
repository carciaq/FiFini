using System;
using System.Numerics;
using Fifini.Core.Ball;

namespace Fifini.Core.SetPieces
{
    /// <summary>Height of the shot: a driven ball (low launch, top spin) or a chip (high launch, back spin).</summary>
    public enum ShotStyle { Driven, Chipped }

    /// <summary>
    /// Turns a <see cref="SetPieceConfig"/> into a <see cref="ShotRequest"/> for the ball solver, and maps the user's
    /// target clicks and "power / curve / height" controls onto the config. Owned by workstream C2.
    /// </summary>
    public static class ShotPlanner
    {
        /// <summary>Grid cells per axis for the snapped target (3 × 3).</summary>
        public const int GridCells = 3;

        /// <summary>Launch-speed range mapped from power 0..1, m/s, for a driven shot.</summary>
        public const float DrivenMinSpeed = 16f, DrivenMaxSpeed = 32f;

        /// <summary>Launch-speed range for a chip, m/s.</summary>
        public const float ChipMinSpeed = 10f, ChipMaxSpeed = 20f;

        /// <summary>Side spin at curve = ±1, rad/s.</summary>
        public const float MaxSideSpin = 60f;

        /// <summary>Top spin of a driven shot / back spin of a chip, rad/s.</summary>
        public const float DrivenTopSpin = 6f, ChipBackSpin = -10f;

        /// <summary>Snaps a normalized goal-mouth target (u, v in 0..1) to the centre of its 3 × 3 cell.</summary>
        public static Vector2 SnapToGrid(Vector2 uv)
        {
            return new Vector2(SnapAxis(uv.X), SnapAxis(uv.Y));
        }

        static float SnapAxis(float x)
        {
            int cell = System.Math.Clamp((int)MathF.Floor(System.Math.Clamp(x, 0f, 1f) * GridCells), 0, GridCells - 1);
            return (cell + 0.5f) / GridCells;
        }

        /// <summary>
        /// Inverse of <see cref="PitchGeometry.GoalMouthPoint"/>: normalized (u, v) of a world point on the goal plane,
        /// clamped to 0..1. Returns false if the point is farther than <paramref name="margin"/> outside the goal mouth.
        /// </summary>
        public static bool GoalTargetFromPoint(Vector3 point, out Vector2 uv, float ballRadius = 0.11f, float margin = 0.5f)
        {
            float w = PitchGeometry.GoalWidth - 2f * ballRadius;
            float h = PitchGeometry.GoalHeight - 2f * ballRadius;
            float u = (point.X - (-PitchGeometry.GoalWidth / 2f + ballRadius)) / w;
            float v = (point.Y - ballRadius) / h;
            bool inside = point.X >= -PitchGeometry.GoalWidth / 2f - margin && point.X <= PitchGeometry.GoalWidth / 2f + margin
                          && point.Y >= -margin && point.Y <= PitchGeometry.GoalHeight + margin;
            uv = new Vector2(System.Math.Clamp(u, 0f, 1f), System.Math.Clamp(v, 0f, 1f));
            return inside;
        }

        /// <summary>
        /// Writes "power" (0..1), "curve" (−1..1, positive bends toward +X) and height style into the config's
        /// <see cref="SetPieceConfig.Speed"/>, <see cref="SetPieceConfig.SideSpin"/>, <see cref="SetPieceConfig.TopSpin"/>
        /// and <see cref="SetPieceConfig.Style"/>.
        /// </summary>
        public static void ApplyControls(SetPieceConfig config, float power, float curve, ShotStyle style)
        {
            power = System.Math.Clamp(power, 0f, 1f);
            curve = System.Math.Clamp(curve, -1f, 1f);
            config.Style = style;
            if (style == ShotStyle.Chipped)
            {
                config.Speed = ChipMinSpeed + (ChipMaxSpeed - ChipMinSpeed) * power;
                config.TopSpin = ChipBackSpin;
            }
            else
            {
                config.Speed = DrivenMinSpeed + (DrivenMaxSpeed - DrivenMinSpeed) * power;
                config.TopSpin = DrivenTopSpin;
            }
            config.SideSpin = curve * MaxSideSpin;
        }

        /// <summary>Power 0..1 that <see cref="ApplyControls"/> would map to the config's current speed.</summary>
        public static float PowerOf(SetPieceConfig config)
        {
            bool chip = config.Style == ShotStyle.Chipped;
            float lo = chip ? ChipMinSpeed : DrivenMinSpeed, hi = chip ? ChipMaxSpeed : DrivenMaxSpeed;
            return System.Math.Clamp((config.Speed - lo) / (hi - lo), 0f, 1f);
        }

        /// <summary>Launch elevation range for the solver, rad: a drive stays low, a chip must go up.</summary>
        public static (float min, float max) ElevationRange(ShotStyle style) =>
            style == ShotStyle.Chipped ? (0.35f, 1.2f) : (-0.3f, 0.45f);

        /// <summary>World-space aim point: the cross target for a corner with <see cref="SetPieceConfig.UseCrossTarget"/>,
        /// otherwise the goal-mouth point of <see cref="SetPieceConfig.GoalTarget"/>.</summary>
        public static Vector3 TargetPoint(SetPieceConfig config, float ballRadius)
        {
            if (config.Type == SetPieceType.Corner && config.UseCrossTarget) return config.CrossTarget;
            return PitchGeometry.GoalMouthPoint(config.GoalTarget.X, config.GoalTarget.Y, ballRadius);
        }

        /// <summary>
        /// The solver request for the configured set piece. The ball starts at <see cref="SetPieceConfig.KickPosition"/>
        /// raised by its radius. Shots at goal from in front of the goal measure the miss on the goal-line plane.
        /// </summary>
        public static ShotRequest BuildRequest(SetPieceConfig config, float ballRadius, float startTime = 0f)
        {
            var start = new Vector3(config.KickPosition.X, ballRadius, config.KickPosition.Z);
            var target = TargetPoint(config, ballRadius);
            bool atGoalFromFront = !(config.Type == SetPieceType.Corner && config.UseCrossTarget) && start.Z > 1f;
            return new ShotRequest
            {
                Start = start,
                Target = target,
                Speed = config.Speed,
                SideSpin = config.SideSpin,
                TopSpin = config.TopSpin,
                StartTime = startTime,
                PlaneNormal = atGoalFromFront ? -Vector3.UnitZ : Vector3.Zero,
            };
        }
    }
}
