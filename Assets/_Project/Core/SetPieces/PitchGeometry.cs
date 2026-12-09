using System.Numerics;

namespace Fifini.Core.SetPieces
{
    /// <summary>
    /// Regulation dimensions (IFAB Laws of the Game) in metres, and the project's coordinate convention:
    /// origin = centre of the goal line, Y up, +Z into the pitch, +X toward the corner flag shown in the scene.
    /// The modelled area spans the full width of the pitch and ~40 m out from the goal line.
    /// </summary>
    public static class PitchGeometry
    {
        public const float GoalWidth = 7.32f;           // inside of posts
        public const float GoalHeight = 2.44f;          // underside of crossbar
        public const float PostDiameter = 0.12f;
        public const float GoalDepthTop = 0.8f;         // net depth at crossbar height
        public const float GoalDepthBottom = 2.0f;      // net depth at ground level

        public const float PitchWidth = 68f;            // standard stadium pitch (105 × 68)
        public const float ModelledLength = 40f;        // how far into the pitch the scene goes

        public const float PenaltyAreaDepth = 16.5f;
        public const float PenaltyAreaWidth = 40.32f;
        public const float GoalAreaDepth = 5.5f;
        public const float GoalAreaWidth = 18.32f;
        public const float PenaltySpotDistance = 11f;
        public const float PenaltyArcRadius = 9.15f;
        public const float CornerArcRadius = 1f;
        public const float CornerFlagHeight = 1.5f;
        public const float LineWidth = 0.12f;
        public const float WallDistance = 9.15f;

        public static Vector3 PenaltySpot => new Vector3(0f, 0f, PenaltySpotDistance);
        public static Vector3 LeftPost => new Vector3(-GoalWidth / 2f, 0f, 0f);
        public static Vector3 RightPost => new Vector3(GoalWidth / 2f, 0f, 0f);
        /// <summary>Corner on +X (the one shown with the simulated flag).</summary>
        public static Vector3 CornerPositiveX => new Vector3(PitchWidth / 2f, 0f, 0f);
        public static Vector3 CornerNegativeX => new Vector3(-PitchWidth / 2f, 0f, 0f);

        public static bool InsidePenaltyArea(Vector3 p) =>
            p.Z >= 0f && p.Z <= PenaltyAreaDepth && System.Math.Abs(p.X) <= PenaltyAreaWidth / 2f;

        public static bool OnPitch(Vector3 p) =>
            p.Z >= 0f && p.Z <= ModelledLength && System.Math.Abs(p.X) <= PitchWidth / 2f;

        /// <summary>Maps a point in the goal mouth (u: 0 = left post (−X), 1 = right post; v: 0 = ground, 1 = bar)
        /// to world space on the goal-line plane.</summary>
        public static Vector3 GoalMouthPoint(float u, float v, float ballRadius = 0.11f)
        {
            float x = -GoalWidth / 2f + ballRadius + u * (GoalWidth - 2f * ballRadius);
            float y = ballRadius + v * (GoalHeight - 2f * ballRadius);
            return new Vector3(x, y, 0f);
        }
    }
}
