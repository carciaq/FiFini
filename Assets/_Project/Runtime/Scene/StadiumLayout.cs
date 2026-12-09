using Fifini.Core.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// Layout of the generated stadium (B4). Pitch dimensions come from <see cref="PitchGeometry"/>; this class
    /// only adds what PitchGeometry does not define: full pitch length (the far half is decoration: it gives the
    /// broadcast camera a believable background), run-off margins and where stands, boards and towers stand.
    /// Coordinates follow the project convention: origin = centre of the goal line, Y up, +Z into the pitch.
    /// </summary>
    public static class StadiumLayout
    {
        /// <summary>Full pitch length (the modelled area is only <see cref="PitchGeometry.ModelledLength"/>).
        /// Matches the 105 × 68 pitch named in PitchGeometry's comment.</summary>
        public const float PitchLength = 105f;

        public const float CentreCircleRadius = 9.15f;
        public const float PenaltySpotRadius = 0.11f;

        /// <summary>Grass beyond the touchlines / goal lines.</summary>
        public const float RunOffSide = 7f;
        public const float RunOffEnd = 7.5f;

        /// <summary>Advertising boards: distance from the touchline / goal line, height, depth.</summary>
        public const float BoardOffsetSide = 4.5f;
        public const float BoardOffsetEnd = 5f;
        public const float BoardHeight = 0.9f;
        public const float BoardSegment = 8f;

        /// <summary>Front of the stands: distance from the touchline / goal line.</summary>
        public const float StandSetbackSide = 9f;
        public const float StandSetbackEnd = 10f;

        /// <summary>Default point the cameras look at when nothing is tracked (between the penalty spot and the
        /// six-yard box).</summary>
        public static Vector3 DefaultFocus => new Vector3(0f, 0.5f, 9f);

        public static float HalfWidth => PitchGeometry.PitchWidth * 0.5f;

        /// <summary>Area covered by the pitch ground mesh (x min/max, z min/max).</summary>
        public static Rect GroundRect => Rect.MinMaxRect(
            -HalfWidth - RunOffSide, -RunOffEnd, HalfWidth + RunOffSide, PitchLength + RunOffEnd);

        /// <summary>Where the corner flag poles go (the +X one is simulated cloth, built by B1).</summary>
        public static Vector3[] CornerPositions => new[]
        {
            new Vector3(HalfWidth, 0f, 0f), new Vector3(-HalfWidth, 0f, 0f),
            new Vector3(HalfWidth, 0f, PitchLength), new Vector3(-HalfWidth, 0f, PitchLength),
        };
    }
}
