using System;
using System.Collections.Generic;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>G2b: <see cref="LevelCatalog"/> content and difficulty curve.</summary>
    public class GameRulesCatalogTests
    {
        static readonly List<LevelDefinition> Levels = LevelCatalog.CreateAll();

        [Fact]
        public void CatalogHasTwelveToFifteenLevels()
        {
            Assert.InRange(Levels.Count, 12, 15);
            Assert.Equal(LevelCatalog.Count, Levels.Count);
        }

        [Fact]
        public void EveryLevelValidates()
        {
            foreach (LevelDefinition l in Levels)
                Assert.True(l.Validate().Count == 0, $"{l.Id}: {string.Join("; ", l.Validate())}");
        }

        [Fact]
        public void IdsAreUniqueAndTitlesAreSet()
        {
            var ids = new HashSet<string>();
            foreach (LevelDefinition l in Levels)
            {
                Assert.True(ids.Add(l.Id), $"duplicate id {l.Id}");
                Assert.False(string.IsNullOrWhiteSpace(l.Title));
            }
        }

        [Fact]
        public void CreateAllReturnsFreshObjects()
        {
            List<LevelDefinition> a = LevelCatalog.CreateAll(), b = LevelCatalog.CreateAll();
            a[0].KeeperSkill = 1f;
            Assert.NotSame(a[0], b[0]);
            Assert.NotEqual(1f, b[0].KeeperSkill);
        }

        [Fact]
        public void BallPositionsArePlausibleAndLegal()
        {
            foreach (LevelDefinition l in Levels)
            {
                Assert.Equal(0f, l.BallPosition.Y);
                Assert.True(SetPieceRules.IsLegal(l.Type, l.Corner, l.BallPosition), $"{l.Id} kick position is not legal");
                switch (l.Type)
                {
                    case SetPieceType.Penalty:
                        Assert.Equal(PitchGeometry.PenaltySpot, l.BallPosition);
                        Assert.Equal(0, l.WallPlayers);
                        break;
                    case SetPieceType.FreeKick:
                        float d = l.BallPosition.Length();
                        Assert.InRange(d, 18f, 30f);
                        Assert.False(SetPieceRules.IsIndirect(l.Type, l.BallPosition), $"{l.Id} is inside the box");
                        Assert.InRange(l.WallPlayers, 3, LevelDefinition.MaxWallPlayers);
                        break;
                    case SetPieceType.Corner:
                        Assert.Equal(0, l.WallPlayers);
                        Assert.Equal(l.Corner == CornerSide.PositiveX, l.BallPosition.X > 0f);
                        break;
                }
            }
        }

        [Fact]
        public void CurveGoesPenaltiesThenFreeKicksThenCornersThenZones()
        {
            int Stage(LevelDefinition l)
            {
                if (l.Target.Zone != null) return 3;
                switch (l.Type)
                {
                    case SetPieceType.Penalty: return 0;
                    case SetPieceType.FreeKick: return 1;
                    default: return 2;
                }
            }
            for (int stage = 0; stage <= 3; stage++)
                Assert.Contains(Levels, l => Stage(l) == stage);
            for (int i = 1; i < Levels.Count; i++)
                Assert.True(Stage(Levels[i]) >= Stage(Levels[i - 1]), $"{Levels[i].Id} comes too early");
            Assert.Equal(SetPieceType.Penalty, Levels[0].Type);
            Assert.Equal(SetPieceType.FreeKick, Levels[1].Type);   // free kicks start at level 2
        }

        [Fact]
        public void KeeperNeverGetsEasier()
        {
            for (int i = 1; i < Levels.Count; i++)
            {
                Assert.True(Levels[i].Goalkeeper);
                Assert.True(Levels[i].KeeperSkill >= Levels[i - 1].KeeperSkill, $"{Levels[i].Id} keeper skill drops");
                Assert.True(Levels[i].KeeperReaction <= Levels[i - 1].KeeperReaction, $"{Levels[i].Id} keeper reacts slower");
            }
            Assert.True(Levels[Levels.Count - 1].KeeperSkill > Levels[0].KeeperSkill);
        }

        [Fact]
        public void FreeKickWallsNeverShrinkAndGrowOverall()
        {
            List<LevelDefinition> fks = Levels.FindAll(l => l.Type == SetPieceType.FreeKick);
            Assert.True(fks.Count >= 4);
            for (int i = 1; i < fks.Count; i++)
                Assert.True(fks[i].WallPlayers >= fks[i - 1].WallPlayers, $"{fks[i].Id} wall shrinks");
            Assert.True(fks[fks.Count - 1].WallPlayers > fks[0].WallPlayers);
        }

        [Fact]
        public void TheLastFreeKicksUseTheFullWall()
        {
            Assert.Contains(Levels, l => l.Type == SetPieceType.FreeKick && l.WallPlayers == LevelDefinition.MaxWallPlayers);
        }

        [Fact]
        public void EveryLevelLeavesRoomForAMiss()
        {
            // Every shot is played and the target is checked after the last one: one miss never fails a level on its own.
            foreach (LevelDefinition l in Levels)
                Assert.True(l.ShotsAllowed > l.Target.GoalsNeeded, $"{l.Id}: {l.Target.GoalsNeeded} of {l.ShotsAllowed} leaves no room for a miss");
        }

        [Fact]
        public void CornersAreWindy()
        {
            float maxPenaltyWind = 0f;
            foreach (LevelDefinition l in Levels)
                if (l.Type == SetPieceType.Penalty) maxPenaltyWind = MathF.Max(maxPenaltyWind, l.WindSpeed);
            foreach (LevelDefinition l in Levels)
                if (l.Type == SetPieceType.Corner) Assert.True(l.WindSpeed >= 3f && l.WindSpeed > maxPenaltyWind, $"{l.Id} is not windy");
        }

        [Fact]
        public void ZoneLevelsUseValidZonesSmallerThanTheGoal()
        {
            List<LevelDefinition> zoned = Levels.FindAll(l => l.Target.Zone != null);
            Assert.True(zoned.Count >= 3);
            foreach (LevelDefinition l in zoned)
            {
                GoalZone z = l.Target.Zone;
                Assert.True(z.IsValid);
                Assert.True((z.UMax - z.UMin) * (z.VMax - z.VMin) < 1f, $"{l.Id} zone is the whole goal");
            }
        }
    }
}
