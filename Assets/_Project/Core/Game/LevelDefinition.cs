using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>
    /// Rectangle of the goal mouth in normalized coordinates (same u, v as <see cref="PitchGeometry.GoalMouthPoint"/>):
    /// u 0..1 from the −X post to the +X post, v 0..1 from the ground to the crossbar.
    /// </summary>
    public sealed class GoalZone
    {
        public float UMin, UMax, VMin, VMax;

        public GoalZone() { UMin = 0f; UMax = 1f; VMin = 0f; VMax = 1f; }

        public GoalZone(float uMin, float uMax, float vMin, float vMax)
        {
            UMin = uMin; UMax = uMax; VMin = vMin; VMax = vMax;
        }

        public bool Contains(Vector2 uv) => uv.X >= UMin && uv.X <= UMax && uv.Y >= VMin && uv.Y <= VMax;

        /// <summary>Inverse of <see cref="PitchGeometry.GoalMouthPoint"/>: goal-line point of the ball centre → (u, v).</summary>
        public static Vector2 ToGoalMouthUv(Vector3 ballCentreOnGoalLine, float ballRadius = 0.11f)
        {
            float u = (ballCentreOnGoalLine.X + PitchGeometry.GoalWidth / 2f - ballRadius) / (PitchGeometry.GoalWidth - 2f * ballRadius);
            float v = (ballCentreOnGoalLine.Y - ballRadius) / (PitchGeometry.GoalHeight - 2f * ballRadius);
            return new Vector2(u, v);
        }

        public bool IsValid =>
            float.IsFinite(UMin) && float.IsFinite(UMax) && float.IsFinite(VMin) && float.IsFinite(VMax) &&
            UMin >= 0f && UMax <= 1f && VMin >= 0f && VMax <= 1f && UMin < UMax && VMin < VMax;
    }

    /// <summary>What the player must do to pass a level: <see cref="GoalsNeeded"/> goals within the level's shots,
    /// counted only inside <see cref="Zone"/> when it is set.</summary>
    public sealed class LevelTarget
    {
        public int GoalsNeeded = 1;

        /// <summary>Null = anywhere in the goal.</summary>
        public GoalZone Zone;
    }

    /// <summary>
    /// One level: a set-piece situation and its target. Data only; the catalog of levels is G2b/G3c's
    /// (<c>LevelCatalog</c>). Positions in pitch coordinates (origin = centre of the goal line, +Z into the pitch).
    /// </summary>
    public sealed class LevelDefinition
    {
        public string Id = "";
        public string Title = "";

        public SetPieceType Type = SetPieceType.Penalty;
        public CornerSide Corner = CornerSide.PositiveX;

        /// <summary>Ball position at kick, on the ground.</summary>
        public Vector3 BallPosition = PitchGeometry.PenaltySpot;

        /// <summary>Shots in one attempt of the level.</summary>
        public int ShotsAllowed = 1;

        public LevelTarget Target = new LevelTarget();

        /// <summary>Players in the free-kick wall, 0 = no wall.</summary>
        public int WallPlayers;

        public bool Goalkeeper = true;
        /// <summary>0 = never saves, 1 = saves everything reachable (as <see cref="SetPieceConfig.GoalkeeperSkill"/>).</summary>
        public float KeeperSkill = 0.5f;
        /// <summary>Goalkeeper reaction delay, s.</summary>
        public float KeeperReaction = 0.25f;

        /// <summary>Wind for this level, m/s, and direction in degrees (see <c>WindSettings.DirectionDegrees</c>).</summary>
        public float WindSpeed = 2f;
        public float WindDirectionDegrees = 90f;

        /// <summary>Same as <see cref="FreeKickWall.MaxPlayers"/>: the runtime wall can't place more.</summary>
        public const int MaxWallPlayers = FreeKickWall.MaxPlayers;

        /// <summary>Problems that make the level unplayable; empty when the level is valid.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrEmpty(Id)) errors.Add("Id is empty");
            if (ShotsAllowed < 1) errors.Add("ShotsAllowed must be at least 1");
            if (Target == null) errors.Add("Target is missing");
            else
            {
                if (Target.GoalsNeeded < 1) errors.Add("Target.GoalsNeeded must be at least 1");
                if (Target.GoalsNeeded > ShotsAllowed) errors.Add("Target.GoalsNeeded is more than ShotsAllowed");
                if (Target.Zone != null && !Target.Zone.IsValid) errors.Add("Target.Zone is not inside the goal mouth");
            }
            if (!(BallPosition.Z > 0f) || !float.IsFinite(BallPosition.X) || !float.IsFinite(BallPosition.Z))
                errors.Add("BallPosition must be on the pitch (Z > 0)");
            if (WallPlayers < 0 || WallPlayers > MaxWallPlayers) errors.Add($"WallPlayers must be 0..{MaxWallPlayers}");
            if (!(KeeperSkill >= 0f && KeeperSkill <= 1f)) errors.Add("KeeperSkill must be 0..1");
            if (!(KeeperReaction >= 0f) || !float.IsFinite(KeeperReaction)) errors.Add("KeeperReaction must be ≥ 0");
            if (!(WindSpeed >= 0f) || !float.IsFinite(WindSpeed)) errors.Add("WindSpeed must be ≥ 0");
            return errors;
        }
    }
}
