using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Game
{
    /// <summary>
    /// The levels of a run, in order (G2b; G3c tuned the data). Difficulty curve:
    /// penalties (keeper wakes up) → free kicks (wall 3 → 6, 18–30 m) → direct corners in wind → zone targets.
    /// Keeper skill never drops and keeper reaction never gets slower from one level to the next; free-kick walls
    /// never shrink. Positions follow the project convention (origin = centre of the goal line, +Z into the pitch,
    /// +X toward the simulated corner flag).
    /// <para>G3c tuning (every shot of a level is played), measured with <see cref="LevelPlayability"/>: the share of a
    /// uniform intent sweep that beats the wall and the keeper (inside the zone for zone levels) falls from ~19% (first
    /// penalty) through ~10 → 6% (free kicks) and ~2% (corners) to ~0.9% (last level). <c>GameLevelPlayabilityTests</c>
    /// prints the table and asserts the bands.</para>
    /// <para>Keeper: he saves most easy balls from the first level on (<see cref="GoalkeeperBrain.SaveChance"/>); skill
    /// decides how often he gets to the hard ones. From a free kick he reaches almost the whole goal, so skill stays
    /// ≤ ~0.5 and the walls and zones make the later levels harder.</para>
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

        /// <summary>Upper part of the goal, post to post (v ≥ 0.45): over the wall, under the bar.</summary>
        public static GoalZone UpperBand() => new GoalZone(0f, 1f, 0.45f, 1f);

        /// <summary>Upper part of the −X half (u ≤ 0.5, v ≥ 0.3).</summary>
        public static GoalZone HighSideNegativeX() => new GoalZone(0f, 0.5f, 0.3f, 1f);

        /// <summary>Corner kick spot inside the arc, as <see cref="SetPieceRules.DefaultKickPosition"/>.</summary>
        static Vector3 CornerKick(CornerSide side) => SetPieceRules.DefaultKickPosition(SetPieceType.Corner, side);

        public static List<LevelDefinition> CreateAll() => new List<LevelDefinition>
        {
            // ---- Penalties -------------------------------------------------------------------------------
            Penalty("pen-1", "First Spot Kick", shots: 2, goals: 1, skill: 0.30f, reaction: 0.22f, wind: 0.5f),
            Penalty("pen-2", "Two From Three", shots: 3, goals: 2, skill: 0.34f, reaction: 0.21f, wind: 0.5f),
            Penalty("pen-3", "The Keeper Wakes Up", shots: 4, goals: 3, skill: 0.38f, reaction: 0.20f, wind: 1f),

            // ---- Free kicks: walls 3 → 6, 18–30 m ---------------------------------------------------------
            FreeKick("fk-1", "Over the Three", new Vector3(-3f, 0f, 25f), wall: 3, shots: 2, goals: 1, skill: 0.38f, reaction: 0.20f, wind: 1f),
            FreeKick("fk-2", "Right of the D", new Vector3(5f, 0f, 22f), wall: 3, shots: 2, goals: 1, skill: 0.39f, reaction: 0.20f, wind: 1.5f),
            FreeKick("fk-3", "Wide Angle", new Vector3(-8f, 0f, 20f), wall: 4, shots: 2, goals: 1, skill: 0.40f, reaction: 0.20f, wind: 2f),
            FreeKick("fk-4", "On the Edge", new Vector3(0f, 0f, 18.5f), wall: 5, shots: 2, goals: 1, skill: 0.41f, reaction: 0.20f, wind: 2f),
            FreeKick("fk-5", "Six in the Way", new Vector3(-12f, 0f, 22f), wall: 6, shots: 3, goals: 2, skill: 0.42f, reaction: 0.19f, wind: 3f),

            // ---- Direct corners in wind (heading 0° = +Z, 90° = +X): the wind blows along the kick, toward the far post ------
            Corner("cn-1", "Bend It In", CornerSide.PositiveX, shots: 3, goals: 1, skill: 0.42f, reaction: 0.19f, wind: 3f, windDir: 270f),
            Corner("cn-2", "Ride the Gale", CornerSide.NegativeX, shots: 3, goals: 1, skill: 0.42f, reaction: 0.19f, wind: 4.5f, windDir: 90f),

            // ---- Zone targets: a goal elsewhere still scores, but does not count for the target --------------
            Zoned(Penalty("zn-1", "Top Corner", shots: 3, goals: 1, skill: 0.42f, reaction: 0.18f, wind: 1f), TopCornerPositiveX()),
            Zoned(FreeKick("zn-2", "Over and Under", new Vector3(-6f, 0f, 23f), wall: 6, shots: 3, goals: 1, skill: 0.42f, reaction: 0.18f,
                           wind: 2f, windDir: 270f),
                  UpperBand()),
            Zoned(Corner("zn-3", "Near Post Gale", CornerSide.PositiveX, shots: 4, goals: 1, skill: 0.48f, reaction: 0.18f, wind: 4.5f, windDir: 270f),
                  NearPostHalfPositiveX()),
            Zoned(FreeKick("zn-4", "Final Curl", new Vector3(2f, 0f, 24f), wall: 6, shots: 5, goals: 2, skill: 0.48f, reaction: 0.18f,
                           wind: 2f, windDir: 90f),
                  HighSideNegativeX()),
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
                                        float skill, float reaction, float wind, float windDir = 70f) =>
            new LevelDefinition
            {
                Id = id, Title = title, Type = SetPieceType.FreeKick, BallPosition = ball,
                ShotsAllowed = shots, Target = new LevelTarget { GoalsNeeded = goals },
                WallPlayers = wall, Goalkeeper = true, KeeperSkill = skill, KeeperReaction = reaction,
                WindSpeed = wind, WindDirectionDegrees = windDir,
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
