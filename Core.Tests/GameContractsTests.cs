using System.Numerics;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>G0: the small helpers that come with the game contracts (Core/Game).</summary>
    public class GameContractsTests
    {
        [Fact]
        public void RunStartsWithThreeLives() => Assert.Equal(3, GameRules.StartingLives);

        [Fact]
        public void GoalZoneUvIsTheInverseOfGoalMouthPoint()
        {
            foreach (var (u, v) in new[] { (0f, 0f), (1f, 1f), (0.25f, 0.8f), (0.9f, 0.1f) })
            {
                Vector2 uv = GoalZone.ToGoalMouthUv(PitchGeometry.GoalMouthPoint(u, v));
                Assert.Equal(u, uv.X, 4);
                Assert.Equal(v, uv.Y, 4);
            }
        }

        [Fact]
        public void GoalZoneContainsAndValidity()
        {
            var topRight = new GoalZone(0.75f, 1f, 0.6f, 1f);
            Assert.True(topRight.IsValid);
            Assert.True(topRight.Contains(new Vector2(0.9f, 0.9f)));
            Assert.False(topRight.Contains(new Vector2(0.5f, 0.9f)));
            Assert.False(topRight.Contains(new Vector2(0.9f, 0.3f)));
            Assert.True(new GoalZone().Contains(new Vector2(0.5f, 0.5f)));
            Assert.False(new GoalZone(0.5f, 0.4f, 0f, 1f).IsValid);
            Assert.False(new GoalZone(-0.1f, 0.4f, 0f, 1f).IsValid);
            Assert.False(new GoalZone(0f, float.NaN, 0f, 1f).IsValid);
        }

        [Fact]
        public void DefaultLevelIsValid() => Assert.Empty(new LevelDefinition { Id = "penalty-1" }.Validate());

        [Fact]
        public void InvalidLevelsAreReported()
        {
            var level = new LevelDefinition
            {
                Id = "",
                ShotsAllowed = 2,
                Target = new LevelTarget { GoalsNeeded = 3, Zone = new GoalZone(0.8f, 0.2f, 0f, 1f) },
                BallPosition = new Vector3(0f, 0f, -5f),
                WallPlayers = 9,
                KeeperSkill = 2f,
                KeeperReaction = -1f,
                WindSpeed = float.NaN,
            };
            var errors = level.Validate();
            Assert.Equal(8, errors.Count);
            Assert.Single(new LevelDefinition { Id = "x", ShotsAllowed = 0, Target = new LevelTarget { GoalsNeeded = 0 } }
                .Validate().FindAll(e => e.StartsWith("ShotsAllowed")));
            Assert.Contains("Target is missing", new LevelDefinition { Id = "x", Target = null }.Validate());
        }

        [Fact]
        public void SwipeMeasuresDurationChordAndPath()
        {
            var swipe = new ShotSwipe();
            Assert.True(swipe.Add(new SwipeSample(new Vector2(0f, 0f), 0f)));
            Assert.True(swipe.Add(new SwipeSample(new Vector2(0.3f, 0.4f), 0.1f)));
            Assert.True(swipe.Add(new SwipeSample(new Vector2(0.6f, 0f), 0.25f)));
            Assert.False(swipe.Add(new SwipeSample(new Vector2(1f, 1f), 0.2f)));          // goes back in time
            Assert.False(swipe.Add(new SwipeSample(new Vector2(float.NaN, 1f), 0.3f)));   // non-finite
            Assert.Equal(3, swipe.Count);
            Assert.Equal(0.25f, swipe.Duration, 5);
            Assert.Equal(new Vector2(0.6f, 0f), swipe.Chord);
            Assert.Equal(1.0f, swipe.PathLength, 5);
            swipe.Clear();
            Assert.Equal(0f, swipe.Duration);
            Assert.Equal(Vector2.Zero, swipe.Chord);
        }

        [Fact]
        public void IntentClampsValuesAndDirection()
        {
            var i = new ShotIntent { Direction = new Vector3(3f, 5f, -4f), Power = 2f, Curve = -3f, Lift = float.NaN }
                .Clamped(-Vector3.UnitZ);
            Assert.Equal(0f, i.Direction.Y);
            Assert.Equal(1f, i.Direction.Length(), 5);
            Assert.Equal(0.6f, i.Direction.X, 5);
            Assert.Equal(1f, i.Power);
            Assert.Equal(-1f, i.Curve);
            Assert.Equal(0f, i.Lift);

            var fallback = new ShotIntent { Direction = Vector3.UnitY }.Clamped(new Vector3(0f, 0f, -2f));
            Assert.Equal(-Vector3.UnitZ, fallback.Direction);
            var noFallback = new ShotIntent().Clamped(Vector3.Zero);
            Assert.Equal(-Vector3.UnitZ, noFallback.Direction);
        }

        [Fact]
        public void BehindBallContextLooksAtTheGoalWithRightTowardMinusX()
        {
            var c = ShotContext.BehindBall(PitchGeometry.PenaltySpot);
            Assert.Equal(-Vector3.UnitZ, c.AimForward);
            Assert.Equal(-Vector3.UnitX, c.ScreenRight);

            var side = ShotContext.BehindBall(new Vector3(10f, 0f, 10f));
            Assert.Equal(1f, side.AimForward.Length(), 5);
            Assert.Equal(0f, Vector3.Dot(side.AimForward, side.ScreenRight), 5);
            Assert.True(side.AimForward.X < 0f && side.AimForward.Z < 0f);
        }

        [Fact]
        public void ShotResultHelpers()
        {
            var goal = ShotResult.Goal(new Vector2(0.9f, 0.9f));
            Assert.True(goal.IsGoal);
            Assert.Equal(new Vector2(0.9f, 0.9f), goal.GoalMouthUv);
            Assert.False(ShotResult.Miss(ShotOutcome.Saved).IsGoal);
        }
    }
}
