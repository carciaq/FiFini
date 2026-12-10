using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>
    /// G3c: <see cref="LevelPlayability"/> (intent sweep with wall and keeper) and the difficulty curve of
    /// <see cref="LevelCatalog"/> measured with it. "Share" = share of the uniform intent grid that scores against the
    /// wall and the keeper (expected value), counted inside the target zone for zone levels.
    /// </summary>
    public class GameLevelPlayabilityTests
    {
        readonly ITestOutputHelper _out;
        public GameLevelPlayabilityTests(ITestOutputHelper output) { _out = output; }

        /// <summary>Catalog levels with their estimate (computed once for the whole class, ~7 s).</summary>
        static readonly Lazy<List<(LevelDefinition level, LevelPlayabilityResult r)>> Catalog =
            new Lazy<List<(LevelDefinition, LevelPlayabilityResult)>>(() =>
            {
                var list = new List<(LevelDefinition, LevelPlayabilityResult)>();
                foreach (var l in LevelCatalog.CreateAll()) list.Add((l, LevelPlayability.Estimate(l)));
                return list;
            });

        /// <summary>Lowest acceptable target share of level <paramref name="i"/> of <paramref name="n"/>: 4% for the first
        /// level, falling geometrically to 0.36% for the last (1% before the keeper learned to save free kicks). The sweep
        /// is over random intents; a player draws the line to the spot he wants (<see cref="DrawnShotSolver"/>); <c>GameFreeKickKeeperTests</c> plays such lines.</summary>
        static float MinShare(int i, int n) => 0.04f * MathF.Pow(0.09f, n > 1 ? i / (float)(n - 1) : 0f);

        /// <summary>A level may be at most this much easier than the one before it (small non-monotonic steps).</summary>
        const float MaxStepUp = 1.3f;

        /// <summary>Coarse grid for the model tests (fast).</summary>
        static LevelPlayabilityResult Coarse(LevelDefinition l) => LevelPlayability.Estimate(l, null, 9, 4, 5, 7);

        static LevelDefinition FreeKick(int wall) => new LevelDefinition
        {
            Id = "fk", Type = SetPieceType.FreeKick, BallPosition = new Vector3(-3f, 0f, 22f), WallPlayers = wall,
            Goalkeeper = true, KeeperSkill = 0.5f, KeeperReaction = 0.25f, WindSpeed = 1f, WindDirectionDegrees = 70f,
        };

        // ---- The catalog ------------------------------------------------------------------------------------------

        [Fact]
        public void PrintsTheDifficultyTable()
        {
            _out.WriteLine($"{"level",-6} {"type",-8} {"open",8} {"open zone",10} {"past wall",10} {"wall+keeper",12} {"target",8}  min");
            var levels = Catalog.Value;
            for (int i = 0; i < levels.Count; i++)
            {
                var (l, r) = levels[i];
                _out.WriteLine($"{l.Id,-6} {l.Type,-8} {r.OpenGoalShare,8:P2} {r.OpenZoneShare,10:P2} {r.PastWallShare,10:P2} " +
                               $"{r.GoalShare,12:P2} {r.ZoneShare,8:P2}  {MinShare(i, levels.Count):P2}");
                Assert.Equal(25 * 7 * 9 * 13, r.Total);
            }
        }

        [Fact]
        public void EveryLevelBeatsWallAndKeeperOftenEnough()
        {
            var levels = Catalog.Value;
            for (int i = 0; i < levels.Count; i++)
            {
                var (l, r) = levels[i];
                float min = MinShare(i, levels.Count);
                Assert.True(r.ZoneShare >= min, $"{l.Id}: only {r.ZoneShare:P2} of the intents meet the target (band ≥ {min:P2})");
            }
        }

        [Fact]
        public void DifficultyRisesAlongTheRun()
        {
            var levels = Catalog.Value;
            for (int i = 1; i < levels.Count; i++)
                // Random intents say little across types (corners have a narrower aim range), so compare within a type.
                if (levels[i].level.Type == levels[i - 1].level.Type)
                Assert.True(levels[i].r.ZoneShare <= levels[i - 1].r.ZoneShare * MaxStepUp,
                            $"{levels[i].level.Id} ({levels[i].r.ZoneShare:P2}) is much easier than {levels[i - 1].level.Id} ({levels[i - 1].r.ZoneShare:P2})");

            float easiestOfLast4 = 0f, hardestOfFirst4 = 1f;
            for (int i = 0; i < 4; i++)
            {
                hardestOfFirst4 = MathF.Min(hardestOfFirst4, levels[i].r.ZoneShare);
                easiestOfLast4 = MathF.Max(easiestOfLast4, levels[levels.Count - 1 - i].r.ZoneShare);
            }
            Assert.True(easiestOfLast4 < hardestOfFirst4, $"last 4 levels (up to {easiestOfLast4:P2}) are not harder than the first 4 (from {hardestOfFirst4:P2})");
        }

        [Fact]
        public void PenaltiesAreNotTrivialAndCornersArePlayable()
        {
            foreach (var (l, r) in Catalog.Value)
            {
                if (l.Type == SetPieceType.Penalty)
                    Assert.True(r.GoalShare <= 0.45f, $"{l.Id}: {r.GoalShare:P2} of the intents score past the keeper (too easy)");
                if (l.Type == SetPieceType.Corner)
                    Assert.True(r.GoalShare >= 0.018f, $"{l.Id}: only {r.GoalShare:P2} of the corners score");
            }
        }

        [Fact]
        public void ZoneTargetsAreReachable()
        {
            foreach (var (l, r) in Catalog.Value)
            {
                if (l.Target.Zone == null) continue;
                Assert.True(r.OpenZoneShare >= 0.015f, $"{l.Id}: only {r.OpenZoneShare:P2} of the intents reach the zone on an open goal");
                Assert.True(r.ZoneShare >= 0.005f, $"{l.Id}: only {r.ZoneShare:P2} of the intents score in the zone past wall and keeper");
            }
        }

        [Fact]
        public void WallsAndKeepersMatter()
        {
            foreach (var (l, r) in Catalog.Value)
            {
                if (l.WallPlayers > 0)
                    Assert.True(r.PastWallShare < r.OpenGoalShare * 0.8f, $"{l.Id}: the wall of {l.WallPlayers} blocks almost nothing");
                Assert.True(r.GoalShare < r.PastWallShare, $"{l.Id}: the keeper saves nothing");
            }
        }

        // ---- The model --------------------------------------------------------------------------------------------

        [Fact]
        public void OpenGoalCountsMatchTheShotTuningSweep()
        {
            var level = FreeKick(5);
            level.Target.Zone = LevelCatalog.TopCornerPositiveX();
            var est = Coarse(level);
            var sweep = LevelShotTuning.Sweep(level, LevelShotTuning.For(level), null, 9, 4, 5, 7);
            Assert.Equal(sweep.Total, est.Total);
            Assert.Equal(sweep.Goals, est.OpenGoals);
            Assert.Equal(sweep.ZoneGoals, est.OpenZoneGoals);
            Assert.True(est.OpenGoals > 0);
        }

        [Fact]
        public void WallBlocksShotsAndBiggerWallsBlockMore()
        {
            var none = Coarse(FreeKick(0));
            var three = Coarse(FreeKick(3));
            var six = Coarse(FreeKick(6));
            Assert.Equal(none.OpenGoals, none.PastWallGoals);
            Assert.Equal(none.OpenGoals, six.OpenGoals);   // the open-goal part ignores the wall
            Assert.True(three.PastWallGoals < none.PastWallGoals);
            Assert.True(six.PastWallGoals < three.PastWallGoals);

            // Penalties and corners never get a wall, even if the data asks for one.
            var penalty = new LevelDefinition { Id = "p", Type = SetPieceType.Penalty, WallPlayers = 5, KeeperSkill = 0.5f };
            var p = Coarse(penalty);
            Assert.Equal(p.OpenGoals, p.PastWallGoals);
        }

        [Fact]
        public void KeeperSkillLowersTheExpectedGoals()
        {
            var level = FreeKick(3);
            level.Goalkeeper = false;
            var noKeeper = Coarse(level);
            Assert.Equal(noKeeper.PastWallGoals, noKeeper.ExpectedGoals, 3);

            level.Goalkeeper = true;
            level.KeeperSkill = 0f;
            var blind = Coarse(level);
            Assert.Equal(blind.PastWallGoals, blind.ExpectedGoals, 3);   // skill 0 never saves

            level.KeeperSkill = 0.5f;
            var half = Coarse(level);
            level.KeeperSkill = 1f;
            var full = Coarse(level);
            Assert.True(half.ExpectedGoals < blind.ExpectedGoals);
            Assert.True(full.ExpectedGoals < half.ExpectedGoals);
            Assert.True(full.ExpectedGoals > 0f, "even a perfect keeper can't reach the top corners");
        }

        [Fact]
        public void SlowerKeeperSavesLessFromThePenaltySpot()
        {
            var level = new LevelDefinition { Id = "p", Type = SetPieceType.Penalty, KeeperSkill = 0.8f, WindSpeed = 0f };
            level.KeeperReaction = 0.15f;
            var quick = Coarse(level);
            level.KeeperReaction = 0.4f;
            var slow = Coarse(level);
            Assert.True(slow.ExpectedGoals > quick.ExpectedGoals);
        }

        [Fact]
        public void ZoneGoalsAreASubsetAndEstimatesAreDeterministic()
        {
            var level = FreeKick(4);
            level.Target.Zone = LevelCatalog.UpperBand();
            var a = Coarse(level);
            var b = Coarse(level);
            Assert.Equal(a.ExpectedGoals, b.ExpectedGoals);
            Assert.Equal(a.ExpectedZoneGoals, b.ExpectedZoneGoals);
            Assert.True(a.OpenZoneGoals <= a.OpenGoals);
            Assert.True(a.ExpectedZoneGoals <= a.ExpectedGoals);
            Assert.True(a.ExpectedZoneGoals > 0f);

            level.Target.Zone = null;
            var c = Coarse(level);
            Assert.Equal(c.ExpectedGoals, c.ExpectedZoneGoals);
            Assert.Equal(c.GoalShare, c.ZoneShare);
        }

        [Fact]
        public void NullLevelThrows()
        {
            Assert.Throws<ArgumentNullException>(() => LevelPlayability.Estimate(null));
        }
    }
}
