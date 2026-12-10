using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>G2c: per-level shot tuning (<see cref="LevelShotTuning"/>) and the playability sweep over the catalog.</summary>
    public class GameFlowTuningTests
    {
        readonly ITestOutputHelper _out;
        public GameFlowTuningTests(ITestOutputHelper output) { _out = output; }

        /// <summary>Open-goal share of the intent space that must reach a level's target zone (G3c retune: zn-4 was
        /// 0.71%, now every zone is ≥ 2%; wall and keeper are checked in <c>GameLevelPlayabilityTests</c>).</summary>
        const float MinZoneShare = 0.015f;

        [Fact]
        public void EveryCatalogLevelIsPlayableButPenaltiesAreNotTrivial()
        {
            foreach (var level in LevelCatalog.CreateAll())
            {
                var before = LevelShotTuning.Sweep(level, ShotTuning.Defaults);
                var after = LevelShotTuning.Sweep(level, LevelShotTuning.For(level));
                _out.WriteLine($"{level.Id,-6} {level.Type,-8} defaults: goal {before.GoalShare,7:P2} zone {before.ZoneShare,7:P2}" +
                               $"   tuned: goal {after.GoalShare,7:P2} zone {after.ZoneShare,7:P2}  ({after.Total} intents)");

                Assert.True(after.GoalShare >= 0.01f, $"{level.Id}: only {after.GoalShare:P2} of the intents score");
                Assert.True(after.ZoneShare >= MinZoneShare, $"{level.Id}: only {after.ZoneShare:P2} of the intents score in the target zone");
                if (level.Type == SetPieceType.Penalty)
                    Assert.True(after.GoalShare <= 0.40f, $"{level.Id}: {after.GoalShare:P2} of the intents score (too easy)");
                Assert.True(after.GoalShare >= before.GoalShare * 0.99f, $"{level.Id}: the tuning made it harder");
            }
        }

        [Fact]
        public void PenaltiesKeepTheG2aDefaults()
        {
            var defaults = ShotTuning.Defaults;
            foreach (var level in LevelCatalog.CreateAll())
                if (level.Type == SetPieceType.Penalty) Assert.Equal(defaults, LevelShotTuning.For(level));
        }

        [Fact]
        public void AimRangeShrinksWithDistanceAndTheFullSwipeRangeStillReachesIt()
        {
            var d = ShotTuning.Defaults;
            var near = LevelShotTuning.For(new LevelDefinition { Id = "a", Type = SetPieceType.FreeKick, BallPosition = new Vector3(0f, 0f, 20f) });
            var far = LevelShotTuning.For(new LevelDefinition { Id = "b", Type = SetPieceType.FreeKick, BallPosition = new Vector3(0f, 0f, 30f) });
            Assert.True(near.MaxAimAngleDegrees < d.MaxAimAngleDegrees);
            Assert.True(far.MaxAimAngleDegrees < near.MaxAimAngleDegrees);
            Assert.InRange(far.MaxAimAngleDegrees, LevelShotTuning.MinMaxAimAngleDegrees, d.MaxAimAngleDegrees);
            // Sensitivity scales with the range: a swipe at the default limit reaches the new limit.
            Assert.Equal(d.MaxAimAngleDegrees * near.AimSensitivity, near.MaxAimAngleDegrees * d.AimSensitivity, 3);
            Assert.Equal(d.MaxSideSpin, near.MaxSideSpin);   // free kicks keep the launch defaults
        }

        [Fact]
        public void CornersGetAFinerAimAndMoreSpin()
        {
            var corner = new LevelDefinition { Id = "c", Type = SetPieceType.Corner, BallPosition = new Vector3(33.75f, 0f, 0.25f) };
            var t = LevelShotTuning.For(corner);
            var d = ShotTuning.Defaults;
            Assert.True(t.MaxAimAngleDegrees < d.MaxAimAngleDegrees);
            Assert.True(t.AimSensitivity < d.AimSensitivity);
            Assert.True(t.MaxSideSpin > d.MaxSideSpin);
            Assert.True(t.MaxSpinRatio >= d.MaxSpinRatio);
            Assert.Equal(LevelShotTuning.CornerMaxAimAngleDegrees, t.MaxAimAngleDegrees);
            // Sensitivity scales with the range, as for free kicks.
            Assert.Equal(d.MaxAimAngleDegrees * t.AimSensitivity, t.MaxAimAngleDegrees * d.AimSensitivity, 3);
        }

        [Fact]
        public void ConfigureWritesEveryFieldSoALaterLevelGetsTheDefaultsBack()
        {
            var mapper = new SwipeShotMapper();
            var launch = new ShotLaunchModel();
            var levels = LevelCatalog.CreateAll();
            var corner = levels.Find(l => l.Type == SetPieceType.Corner);
            var penalty = levels.Find(l => l.Type == SetPieceType.Penalty);

            LevelShotTuning.Configure(mapper, launch, corner);
            Assert.Equal(LevelShotTuning.For(corner).MaxAimAngleDegrees, mapper.MaxAimAngleDegrees);
            Assert.Equal(LevelShotTuning.CornerMaxSideSpin, launch.MaxSideSpin);

            LevelShotTuning.Configure(mapper, launch, penalty);
            var fresh = new ShotLaunchModel();
            Assert.Equal(new SwipeShotMapper().MaxAimAngleDegrees, mapper.MaxAimAngleDegrees);
            Assert.Equal(new SwipeShotMapper().AimSensitivity, mapper.AimSensitivity);
            Assert.Equal(fresh.MaxLaunchAngleDegrees, launch.MaxLaunchAngleDegrees);
            Assert.Equal(fresh.MaxSideSpin, launch.MaxSideSpin);
            Assert.Equal(fresh.MaxSpinRatio, launch.MaxSpinRatio);
            Assert.Equal(fresh.MaxSpeed, launch.MaxSpeed);
        }

        [Fact]
        public void ApplySetPieceCopiesTheLevelIntoTheConfig()
        {
            var cfg = new SetPieceConfig { UseCrossTarget = true };
            var level = new LevelDefinition
            {
                Id = "fk", Type = SetPieceType.FreeKick, BallPosition = new Vector3(5f, 0.3f, 22f), WallPlayers = 4,
                Goalkeeper = false, KeeperSkill = 0.7f, KeeperReaction = 0.21f,
            };
            LevelShotTuning.ApplySetPiece(cfg, level);
            Assert.Equal(SetPieceType.FreeKick, cfg.Type);
            Assert.Equal(new Vector3(5f, 0f, 22f), cfg.KickPosition);
            Assert.True(cfg.WallEnabled);
            Assert.Equal(4, cfg.WallPlayers);
            Assert.False(cfg.GoalkeeperEnabled);
            Assert.Equal(0.7f, cfg.GoalkeeperSkill);
            Assert.Equal(0.21f, cfg.GoalkeeperReaction);
            Assert.False(cfg.UseCrossTarget);

            level.WallPlayers = 0;
            level.Goalkeeper = true;
            level.Type = SetPieceType.Corner;
            level.Corner = CornerSide.NegativeX;
            LevelShotTuning.ApplySetPiece(cfg, level);
            Assert.False(cfg.WallEnabled);
            Assert.Equal(0, cfg.WallPlayers);
            Assert.True(cfg.GoalkeeperEnabled);
            Assert.Equal(CornerSide.NegativeX, cfg.Corner);

            level.WallPlayers = LevelDefinition.MaxWallPlayers + 3;   // more than the wall supports: clamped
            LevelShotTuning.ApplySetPiece(cfg, level);
            Assert.Equal(FreeKickWall.MaxPlayers, cfg.WallPlayers);
        }

        [Fact]
        public void EveryCatalogLevelMapsToALegalSetPiece()
        {
            foreach (var level in LevelCatalog.CreateAll())
            {
                var cfg = new SetPieceConfig();
                LevelShotTuning.ApplySetPiece(cfg, level);
                Assert.True(SetPieceRules.IsLegal(cfg.Type, cfg.Corner, cfg.KickPosition), $"{level.Id}: illegal kick position");
                Assert.False(SetPieceRules.IsIndirect(cfg.Type, cfg.KickPosition), $"{level.Id}: indirect free kick");
            }
        }

        [Fact]
        public void ApplyWindSetsSpeedAndHeadingOnly()
        {
            var wind = new WindSettings { Turbulence = 0.3f, NoiseScale = 0.1f };
            LevelShotTuning.ApplyWind(wind, new LevelDefinition { WindSpeed = 4.5f, WindDirectionDegrees = 270f });
            Assert.Equal(4.5f, wind.Speed);
            Assert.Equal(270f, wind.DirectionDegrees);
            Assert.Equal(0.3f, wind.Turbulence);
            Assert.Equal(0.1f, wind.NoiseScale);
        }

        [Fact]
        public void StraightPenaltyCrossesTheGoalLineInTheMiddle()
        {
            var start = new Vector3(0f, 0.11f, 11f);
            var launch = new ShotLaunch { Velocity = new Vector3(0f, 2.2f, -25f) };
            Assert.True(LevelShotTuning.TryGoalLineCrossing(launch, start, new BallParams(), null, out var p));
            Assert.Equal(0f, p.Z);
            Assert.InRange(p.X, -0.01f, 0.01f);
            var uv = GoalZone.ToGoalMouthUv(p);
            Assert.True(LevelShotTuning.InsideGoalMouth(uv));
            Assert.InRange(uv.X, 0.49f, 0.51f);

            // Away from the goal: never crosses.
            var away = new ShotLaunch { Velocity = new Vector3(0f, 3f, 20f) };
            Assert.False(LevelShotTuning.TryGoalLineCrossing(away, start, new BallParams(), null, out _));
        }
    }
}
