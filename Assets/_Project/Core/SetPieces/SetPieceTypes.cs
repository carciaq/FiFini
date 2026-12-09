using System.Numerics;

namespace Fifini.Core.SetPieces
{
    public enum SetPieceType { Corner, Penalty, FreeKick }

    public enum CornerSide { PositiveX, NegativeX }

    /// <summary>States of a set-piece sequence. Owned by workstream C2.</summary>
    public enum SequencePhase { Setup, Aim, RunUp, Contact, Flight, Result, Replay }

    public enum ShotOutcome { None, Goal, Saved, Post, Wide, Over, Blocked }

    /// <summary>Height of the shot: a driven ball (low launch, top spin) or a chip (high launch, back spin).</summary>
    public enum ShotStyle { Driven, Chipped }

    /// <summary>Everything the user configures before a set piece is played.</summary>
    public sealed class SetPieceConfig
    {
        public SetPieceType Type = SetPieceType.Penalty;
        public CornerSide Corner = CornerSide.PositiveX;

        /// <summary>Ball position at kick (ground level). Fixed for penalties, the corner arc for corners.</summary>
        public Vector3 KickPosition = PitchGeometry.PenaltySpot;

        /// <summary>Target in the goal mouth, normalized (see PitchGeometry.GoalMouthPoint).</summary>
        public Vector2 GoalTarget = new Vector2(0.85f, 0.75f);

        /// <summary>For corners: a point in the box instead of the goal (cross), if UseCrossTarget.</summary>
        public Vector3 CrossTarget = new Vector3(0f, 1.8f, 6f);
        public bool UseCrossTarget;

        public float Speed = 25f;
        public float SideSpin;
        public float TopSpin;

        /// <summary>Driven (low) or chipped (high) shot; mapped to speed/spin by ShotPlanner (C2).</summary>
        public ShotStyle Style = ShotStyle.Driven;

        public bool WallEnabled = true;
        public int WallPlayers = 4;
        public bool GoalkeeperEnabled = true;
        /// <summary>0 = never saves, 1 = saves everything reachable.</summary>
        public float GoalkeeperSkill = 0.5f;
        /// <summary>Goalkeeper reaction delay, s.</summary>
        public float GoalkeeperReaction = 0.25f;

        public SetPieceConfig Clone() => (SetPieceConfig)MemberwiseClone();
    }
}
