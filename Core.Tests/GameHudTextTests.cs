using System.Numerics;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>G3a: HUD words generated from level data (<see cref="GameHudText"/>).</summary>
    public class GameHudTextTests
    {
        static readonly Vector3 Penalty = PitchGeometry.PenaltySpot;
        static Vector3 CornerPositiveX => SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.PositiveX);
        static Vector3 CornerNegativeX => SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.NegativeX);

        static LevelDefinition Level(int shots, int goals, GoalZone zone = null, SetPieceType type = SetPieceType.Penalty,
                                     Vector3? ball = null) => new LevelDefinition
        {
            Id = "t", Type = type, ShotsAllowed = shots, BallPosition = ball ?? PitchGeometry.PenaltySpot,
            Target = new LevelTarget { GoalsNeeded = goals, Zone = zone },
        };

        [Theory]
        [InlineData(ShotOutcome.Goal, "GOAL")]
        [InlineData(ShotOutcome.Saved, "SAVED")]
        [InlineData(ShotOutcome.Post, "POST")]
        [InlineData(ShotOutcome.Wide, "WIDE")]
        [InlineData(ShotOutcome.Over, "OVER")]
        [InlineData(ShotOutcome.Blocked, "BLOCKED")]
        [InlineData(ShotOutcome.None, "MISS")]
        public void OutcomeBannerWords(ShotOutcome outcome, string expected) =>
            Assert.Equal(expected, GameHudText.OutcomeBanner(outcome));

        [Fact]
        public void TargetTextForCountsAndSetPieces()
        {
            Assert.Equal("Score the penalty", GameHudText.TargetText(Level(1, 1)));
            Assert.Equal("Score the free kick", GameHudText.TargetText(Level(1, 1, type: SetPieceType.FreeKick, ball: new Vector3(0, 0, 25))));
            Assert.Equal("Score 2 of 3", GameHudText.TargetText(Level(3, 2)));
            Assert.Equal("Score all 3", GameHudText.TargetText(Level(3, 3)));
            Assert.Equal("", GameHudText.TargetText(null));
        }

        [Fact]
        public void PenaltyPositiveXIsOnTheShootersLeft()
        {
            // Behind the ball looking at the goal (−Z), screen right is −X: the +X post is on the left.
            Assert.Equal("left", GameHudText.SideWord(+1, Penalty));
            Assert.Equal("right", GameHudText.SideWord(-1, Penalty));
            Assert.Equal("the top-left corner", GameHudText.ZonePhrase(LevelCatalog.TopCornerPositiveX(), Penalty));
            Assert.Equal("the top-right corner", GameHudText.ZonePhrase(LevelCatalog.TopCornerNegativeX(), Penalty));
        }

        [Fact]
        public void ZoneTargetText()
        {
            var level = Level(3, 1, LevelCatalog.TopCornerPositiveX());
            Assert.Equal("Score 1 of 3 in the top-left corner", GameHudText.TargetText(level));
        }

        [Fact]
        public void ZonePhrasesForHalvesAndBands()
        {
            Assert.Equal("the left half of the goal", GameHudText.ZonePhrase(new GoalZone(0.5f, 1f, 0f, 1f), Penalty));
            Assert.Equal("the right half of the goal", GameHudText.ZonePhrase(new GoalZone(0f, 0.5f, 0f, 1f), Penalty));
            Assert.Equal("the top half of the goal", GameHudText.ZonePhrase(new GoalZone(0f, 1f, 0.5f, 1f), Penalty));
            Assert.Equal("the bottom half of the goal", GameHudText.ZonePhrase(new GoalZone(0f, 1f, 0f, 0.5f), Penalty));
            Assert.Equal("the bottom-right corner", GameHudText.ZonePhrase(new GoalZone(0f, 0.3f, 0f, 0.4f), Penalty));
            Assert.Equal("the left side of the goal", GameHudText.ZonePhrase(new GoalZone(0.7f, 1f, 0f, 1f), Penalty));
            Assert.Equal("the top left quarter of the goal", GameHudText.ZonePhrase(new GoalZone(0.5f, 1f, 0.5f, 1f), Penalty));
            Assert.Equal("the middle of the goal", GameHudText.ZonePhrase(new GoalZone(0.3f, 0.7f, 0f, 1f), Penalty));
            Assert.Equal("the goal", GameHudText.ZonePhrase(new GoalZone(), Penalty));
            Assert.Equal("the top half of the goal", GameHudText.ZonePhrase(LevelCatalog.UpperBand(), Penalty));
            Assert.Equal("the upper right part of the goal", GameHudText.ZonePhrase(LevelCatalog.HighSideNegativeX(), Penalty));
            Assert.Equal("the upper part of the goal", GameHudText.ZonePhrase(new GoalZone(0f, 1f, 0.3f, 1f), Penalty));
        }

        [Fact]
        public void WholeGoalZoneAddsNoWords() =>
            Assert.Equal("Score 2 of 3", GameHudText.TargetText(Level(3, 2, new GoalZone())));

        [Fact]
        public void CornersUseNearAndFarPost()
        {
            Assert.True(GameHudText.UsesNearFarPost(CornerPositiveX));
            Assert.False(GameHudText.UsesNearFarPost(Penalty));
            Assert.False(GameHudText.UsesNearFarPost(new Vector3(-8f, 0f, 20f)));

            Assert.Equal("the near-post half of the goal", GameHudText.ZonePhrase(LevelCatalog.NearPostHalfPositiveX(), CornerPositiveX));
            Assert.Equal("the far-post half of the goal", GameHudText.ZonePhrase(LevelCatalog.NearPostHalfPositiveX(), CornerNegativeX));
            Assert.Equal("the top corner at the far post", GameHudText.ZonePhrase(LevelCatalog.TopCornerNegativeX(), CornerPositiveX));
        }

        [Fact]
        public void EveryCatalogLevelHasTargetText()
        {
            foreach (var level in LevelCatalog.CreateAll())
            {
                string text = GameHudText.TargetText(level);
                Assert.StartsWith("Score ", text);
                if (level.Target.Zone != null) Assert.Contains(" in the ", text);
                foreach (char c in text) Assert.True(c < 128, $"non-ASCII character in '{text}'");
            }
        }

        [Fact]
        public void WindArrowIsRelativeToTheShootingDirection()
        {
            // Penalty: the shooter looks along −Z.
            Assert.Equal(0f, GameHudText.WindScreenAngleDegrees(180f, Penalty), 3);      // toward −Z = toward the goal
            Assert.Equal(180f, System.Math.Abs(GameHudText.WindScreenAngleDegrees(0f, Penalty)), 3); // into the face
            Assert.Equal(-90f, GameHudText.WindScreenAngleDegrees(90f, Penalty), 3);     // toward +X = to the left
            Assert.Equal(90f, GameHudText.WindScreenAngleDegrees(270f, Penalty), 3);     // toward −X = to the right

            // Corner on +X: the shooter looks roughly along −X, so a wind toward −X blows toward the goal.
            Assert.True(System.Math.Abs(GameHudText.WindScreenAngleDegrees(270f, CornerPositiveX)) < 10f);
        }

        [Fact]
        public void WindWordsAndSpeed()
        {
            Assert.Equal("toward the goal", GameHudText.WindWords(10f));
            Assert.Equal("into your face", GameHudText.WindWords(-170f));
            Assert.Equal("left to right", GameHudText.WindWords(90f));
            Assert.Equal("right to left", GameHudText.WindWords(-90f));
            Assert.Equal("right to left", GameHudText.WindWords(270f));
            Assert.Equal("Calm", GameHudText.WindSpeedText(0.1f));
            Assert.Equal("3.5 m/s", GameHudText.WindSpeedText(3.5f));
            var level = Level(1, 1);
            level.WindSpeed = 2f; level.WindDirectionDegrees = 90f;
            Assert.Equal("Wind 2.0 m/s, right to left", GameHudText.WindSummary(level));
            level.WindSpeed = 0f;
            Assert.Equal("No wind", GameHudText.WindSummary(level));
        }

        [Fact]
        public void ShotMarksFollowTheTargetRules()
        {
            var zoned = Level(3, 1, LevelCatalog.TopCornerPositiveX());
            Assert.Equal(HudShotMark.Goal, GameHudText.MarkFor(zoned, ShotResult.Goal(new Vector2(0.9f, 0.9f))));
            Assert.Equal(HudShotMark.GoalOutsideZone, GameHudText.MarkFor(zoned, ShotResult.Goal(new Vector2(0.5f, 0.2f))));
            Assert.Equal(HudShotMark.Miss, GameHudText.MarkFor(zoned, ShotResult.Miss(ShotOutcome.Saved)));
            Assert.Equal(HudShotMark.Goal, GameHudText.MarkFor(Level(3, 1), ShotResult.Goal(new Vector2(0.5f, 0.2f))));
        }

        [Fact]
        public void DisplayShotNumberPerPhase()
        {
            Assert.Equal(1, GameHudText.DisplayShotNumber(GamePhase.Aim, 0, 3));
            Assert.Equal(2, GameHudText.DisplayShotNumber(GamePhase.Flight, 1, 3));
            Assert.Equal(2, GameHudText.DisplayShotNumber(GamePhase.Result, 2, 3));
            Assert.Equal(3, GameHudText.DisplayShotNumber(GamePhase.Result, 3, 3));
            Assert.Equal(3, GameHudText.DisplayShotNumber(GamePhase.Aim, 5, 3));
            Assert.Equal(1, GameHudText.DisplayShotNumber(GamePhase.LevelIntro, 0, 3));
        }

        [Fact]
        public void SmallTexts()
        {
            Assert.Equal("Level 3 / 14", GameHudText.LevelHeader(3, 14));
            Assert.Equal("Shot 2 / 3", GameHudText.ShotCounter(2, 3));
            Assert.Equal("Target 1/2", GameHudText.TargetProgress(1, 2));
            Assert.Equal("1 goal", GameHudText.Count(1, "goal"));
            Assert.Equal("0 goals", GameHudText.Count(0, "goal"));
            Assert.Equal("2 lives", GameHudText.Count(2, "life", "lives"));
            Assert.Equal("No wall", GameHudText.WallText(0));
            Assert.Equal("Wall of 4", GameHudText.WallText(4));
            Assert.Equal(-90f, GameHudText.NormalizeDegrees(270f), 3);
            Assert.Equal(180f, GameHudText.NormalizeDegrees(-180f), 3);
        }
    }
}
