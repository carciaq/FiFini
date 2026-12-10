using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>
    /// The levels of a run, in order (G2b; G3c tunes the data). Difficulty curve:
    /// penalties (keeper wakes up) → free kicks (wall 3 → 5, 18–30 m) → direct corners in wind → zone targets.
    /// Keeper skill never drops and keeper reaction never gets slower from one level to the next; free-kick walls
    /// never shrink. Positions follow the project convention (origin = centre of the goal line, +Z into the pitch,
    /// +X toward the simulated corner flag).
    /// <para><see cref="CreateAll"/> builds fresh <see cref="LevelDefinition"/> objects on every call, so callers may
    /// tweak them without changing the catalog.</para>
    /// </summary>
    public static class LevelCatalog
    {
        /// <summary>Number of levels in <see cref="CreateAll"/>.</summary>
        public const int Count = 14;

        /// <summary>Top corner on the +X side (u ≥ 0.7, v ≥ 0.55).</summary>
        public static GoalZone TopCornerPositiveX() => new GoalZone(0.7f, 1f, 0.55f, 1f);

        /// <summary>Top corner on the −X side (u ≤ 0.3, v ≥ 0.55).</summary>
        public static GoalZone TopCornerNegativeX() => new GoalZone(0f, 0.3f, 0.55f, 1f);

        /// <summary>Half of the goal nearest to the +X corner flag.</summary>
        public static GoalZone NearPostHalfPositiveX() => new GoalZone(0.5f, 1f, 0f, 1f);

        /// <summary>Corner kick spot inside the arc, as <see cref="SetPieceRules.DefaultKickPosition"/>.</summary>
        static Vector3 CornerKick(CornerSide side) => SetPieceRules.DefaultKickPosition(SetPieceType.Corner, side);

        public static List<LevelDefinition> CreateAll() => new List<LevelDefinition>
        {
            // ---- Penalties -------------------------------------------------------------------------------
            Penalty("pen-1", "First Spot Kick", shots: 1, goals: 1, skill: 0.20f, reaction: 0.35f, wind: 0.5f),
            Penalty("pen-2", "Two From Three", shots: 3, goals: 2, skill: 0.30f, reaction: 0.32f, wind: 0.5f),
            Penalty("pen-3", "The Keeper Wakes Up", shots: 5, goals: 4, skill: 0.40f, reaction: 0.30f, wind: 1f),

            // ---- Free kicks: walls 3 → 5, 18–30 m ---------------------------------------------------------
            FreeKick("fk-1", "Over the Three", new Vector3(-3f, 0f, 25f), wall: 3, shots: 2, goals: 1, skill: 0.45f, reaction: 0.29f, wind: 1f),
            FreeKick("fk-2", "Right of the D", new Vector3(5f, 0f, 22f), wall: 3, shots: 2, goals: 1, skill: 0.50f, reaction: 0.28f, wind: 1.5f),
            FreeKick("fk-3", "Wide Angle", new Vector3(-8f, 0f, 20f), wall: 4, shots: 2, goals: 1, skill: 0.55f, reaction: 0.27f, wind: 2f),
            FreeKick("fk-4", "On the Edge", new Vector3(0f, 0f, 18.5f), wall: 5, shots: 2, goals: 1, skill: 0.60f, reaction: 0.26f, wind: 2f),
            FreeKick("fk-5", "Long Range", new Vector3(10f, 0f, 28f), wall: 5, shots: 3, goals: 2, skill: 0.65f, reaction: 0.25f, wind: 2.5f),

            // ---- Direct corners in wind (heading 0° = +Z, 90° = +X): cn-1 wind helps, cn-2 blows against --------------------------------------------------------------------
            Corner("cn-1", "Bend It In", CornerSide.PositiveX, shots: 3, goals: 1, skill: 0.65f, reaction: 0.25f, wind: 3f, windDir: 270f),
            Corner("cn-2", "Into the Wind", CornerSide.NegativeX, shots: 3, goals: 1, skill: 0.70f, reaction: 0.24f, wind: 4.5f, windDir: 270f),

            // ---- Zone targets: a goal elsewhere still scores, but does not count for the target --------------
            Zoned(Penalty("zn-1", "Top Corner", shots: 3, goals: 1, skill: 0.70f, reaction: 0.23f, wind: 1f), TopCornerPositiveX()),
            Zoned(FreeKick("zn-2", "Far Post, High", new Vector3(-6f, 0f, 23f), wall: 5, shots: 3, goals: 1, skill: 0.75f, reaction: 0.22f, wind: 3f),
                  TopCornerPositiveX()),
            Zoned(Corner("zn-3", "Near Post Gale", CornerSide.PositiveX, shots: 4, goals: 1, skill: 0.75f, reaction: 0.22f, wind: 5f, windDir: 270f),
                  NearPostHalfPositiveX()),
            Zoned(FreeKick("zn-4", "Final Curl", new Vector3(3f, 0f, 27f), wall: 6, shots: 4, goals: 2, skill: 0.80f, reaction: 0.20f, wind: 4f),
                  TopCornerNegativeX()),
        };

        static LevelDefinition Penalty(string id, string title, int shots, int goals, float skill, float reaction, float wind) =>
            new LevelDefinition
            {
                Id = id, Title = title, Type = SetPieceType.Penalty, BallPosition = PitchGeometry.PenaltySpot,
                ShotsAllowed = shots, Target = new LevelTarget { GoalsNeeded = goals },
                WallPlayers = 0, Goalkeeper = true, KeeperSkill = skill, KeeperReaction = reaction,
                WindSpeed = wind, WindDirectionDegrees = 90f,
            };

        static LevelDefinition FreeKick(string id, string title, Vector3 ball, int wall, int shots, int goals,
                                        float skill, float reaction, float wind) =>
            new LevelDefinition
            {
                Id = id, Title = title, Type = SetPieceType.FreeKick, BallPosition = ball,
                ShotsAllowed = shots, Target = new LevelTarget { GoalsNeeded = goals },
                WallPlayers = wall, Goalkeeper = true, KeeperSkill = skill, KeeperReaction = reaction,
                WindSpeed = wind, WindDirectionDegrees = 70f,
            };

        static LevelDefinition Corner(string id, string title, CornerSide side, int shots, int goals,
                                      float skill, float reaction, float wind, float windDir) =>
            new LevelDefinition
            {
                Id = id, Title = title, Type = SetPieceType.Corner, Corner = side, BallPosition = CornerKick(side),
                ShotsAllowed = shots, Target = new LevelTarget { GoalsNeeded = goals },
                WallPlayers = 0, Goalkeeper = true, KeeperSkill = skill, KeeperReaction = reaction,
                WindSpeed = wind, WindDirectionDegrees = windDir,
            };

        static LevelDefinition Zoned(LevelDefinition level, GoalZone zone)
        {
            level.Target.Zone = zone;
            return level;
        }
    }
}
