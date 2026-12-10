using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>G2d: pure camera math of the game cameras (<see cref="GameCameraFraming"/>).</summary>
    public class GameCameraFramingTests
    {
        const float Aspect = 16f / 9f;

        readonly ITestOutputHelper _out;
        public GameCameraFramingTests(ITestOutputHelper output) { _out = output; }

        static readonly GameCameraSettings Settings = new GameCameraSettings();

        static Vector3[] GoalMouthCorners => new[]
        {
            new Vector3(-PitchGeometry.GoalWidth / 2f, 0f, 0f),
            new Vector3(PitchGeometry.GoalWidth / 2f, 0f, 0f),
            new Vector3(-PitchGeometry.GoalWidth / 2f, PitchGeometry.GoalHeight, 0f),
            new Vector3(PitchGeometry.GoalWidth / 2f, PitchGeometry.GoalHeight, 0f),
        };

        public static IEnumerable<object[]> AimBallPositions()
        {
            var seen = new HashSet<Vector3>();
            foreach (var level in LevelCatalog.CreateAll())
                if (seen.Add(level.BallPosition)) yield return new object[] { level.Id, level.BallPosition };
            yield return new object[] { "corner+X", SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.PositiveX) };
            yield return new object[] { "corner-X", SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.NegativeX) };
            yield return new object[] { "penalty", PitchGeometry.PenaltySpot };
            yield return new object[] { "fk-far", new Vector3(0f, 0f, 30f) };
            yield return new object[] { "touchline", new Vector3(30f, 0f, 12f) };
        }

        static Vector3 BallCentre(Vector3 ball) => new Vector3(ball.X, Settings.BallRadius, ball.Z);

        [Theory]
        [MemberData(nameof(AimBallPositions))]
        public void Aim_IsBehindTheBall_OnTheGoalLine(string id, Vector3 ball)
        {
            var pose = GameCameraFraming.AimPose(ball);
            Vector3 toGoal = GameCameraFraming.AimAxis(ball);
            Vector3 toCamera = pose.Position - ball;
            toCamera.Y = 0f;
            Assert.True(Vector3.Dot(toCamera, toGoal) < -1f, $"{id}: camera not behind the ball ({pose.Position})");
            float back = -Vector3.Dot(toCamera, toGoal);
            Assert.InRange(back, Settings.AimMinDistance - 1e-3f, Settings.AimDistance + 1e-3f);
            Assert.InRange(pose.Position.Y, 1.6f, 3.0f);
        }

        [Theory]
        [MemberData(nameof(AimBallPositions))]
        public void Aim_FlatForward_MatchesSwipeContext(string id, Vector3 ball)
        {
            var pose = GameCameraFraming.AimPose(ball);
            var flat = new Vector3(pose.Forward.X, 0f, pose.Forward.Z);
            flat = Vector3.Normalize(flat);
            var ctx = ShotContext.BehindBall(ball);
            Assert.True(Vector3.Dot(flat, ctx.AimForward) > 0.9999f, $"{id}: forward {flat} vs swipe context {ctx.AimForward}");
        }

        [Theory]
        [MemberData(nameof(AimBallPositions))]
        public void Aim_FramesBallInLowerHalf_AndWholeGoalMouth(string id, Vector3 ball)
        {
            var pose = GameCameraFraming.AimPose(ball);
            Vector3 vp = GameCameraFraming.ViewportPoint(pose, BallCentre(ball), Aspect);
            Assert.True(vp.Z > 0f, $"{id}: ball behind the camera");
            Assert.InRange(vp.Y, 0.05f, 0.5f);
            Assert.InRange(vp.X, 0.05f, 0.95f);
            foreach (var c in GoalMouthCorners)
                Assert.True(GameCameraFraming.IsInView(pose, c, Aspect, 0.02f), $"{id}: goal corner {c} out of frame {GameCameraFraming.ViewportPoint(pose, c, Aspect)}");
        }

        public static IEnumerable<object[]> FreeKicks()
        {
            foreach (var level in LevelCatalog.CreateAll())
                if (level.Type == SetPieceType.FreeKick)
                    foreach (float pan in new[] { -35f, -18f, 0f, 18f, 35f }) yield return new object[] { level.Id, pan };
        }

        [Theory]
        [MemberData(nameof(FreeKicks))]
        public void FreeKickAim_ShowsBallGoalAndKeeperFromEverySide(string id, float pan)
        {
            var level = LevelCatalog.CreateAll().Find(l => l.Id == id);
            var pose = GameCameraFraming.LevelAimPose(level, level.BallPosition, pan);
            Assert.True(GameCameraBounds.Default.Contains(pose.Position), $"{id}: {pose.Position}");
            foreach (float aspect in new[] { 16f / 10f, Aspect })
            {
                Assert.True(GameCameraFraming.IsInView(pose, BallCentre(level.BallPosition), aspect, 0.04f), $"{id} {pan}: ball out of frame");
                foreach (var c in GoalMouthCorners)
                {
                    Assert.True(GameCameraFraming.IsInView(pose, c, aspect, 0.04f), $"{id} {pan}: goal corner {c} out of frame");
                    Vector3 vp = GameCameraFraming.ViewportPoint(pose, c, aspect);
                    Assert.True(vp.Y > 0.5f, $"{id} {pan}: the goal reaches down to the level panel ({vp})");
                }
            }

            // Nobody in the (standing) wall hides the goal mouth or the keeper, from head to feet.
            var wall = new FreeKickWall();
            wall.Layout(level.BallPosition, level.WallPlayers);
            for (float x = -3.6f; x <= 3.61f; x += 0.6f)
                for (float y = 0.1f; y <= 2.4f; y += 0.46f)
                {
                    var target = new Vector3(x, y, 0.3f);
                    for (int i = 1; i < 400; i++)
                    {
                        Vector3 p = Vector3.Lerp(pose.Position, target, i / 400f);
                        foreach (var player in wall.Shapes)
                            Assert.False(player.Intersect(p, 0.01f, out _, out _), $"{id} {pan}: the wall hides {target}");
                    }
                }
        }

        [Fact]
        public void FreeKickAim_MovesToTheAskedSideAndIsLimited()
        {
            var ball = new Vector3(0f, 0f, 24f);
            Assert.True(GameCameraFraming.FreeKickAimPose(ball, 20f).Position.X < -1f);    // the kicker's right is −X
            Assert.True(GameCameraFraming.FreeKickAimPose(ball, -20f).Position.X > 1f);
            Assert.Equal(0f, GameCameraFraming.FreeKickAimPose(ball, 0f).Position.X, 3);
            Assert.Equal(GameCameraFraming.FreeKickAimPose(ball, 35f).Position, GameCameraFraming.FreeKickAimPose(ball, 90f).Position);
            Assert.Equal(GameCameraFraming.FreeKickAimPose(ball, 0f).Position, GameCameraFraming.FreeKickAimPose(ball, float.NaN).Position);
        }

        [Fact]
        public void Aim_Report()
        {
            foreach (var row in AimBallPositions())
            {
                var ball = (Vector3)row[1];
                var pose = GameCameraFraming.AimPose(ball);
                Vector3 vp = GameCameraFraming.ViewportPoint(pose, BallCentre(ball), Aspect);
                Vector3 bar = GameCameraFraming.ViewportPoint(pose, new Vector3(0f, PitchGeometry.GoalHeight, 0f), Aspect);
                float pitch = MathF.Asin(pose.Forward.Y) * 180f / MathF.PI;
                _out.WriteLine($"{row[0],-10} ball {ball} cam {pose.Position} pitch {pitch:F1}° ballY {vp.Y:F2} barY {bar.Y:F2}");
            }
        }

        [Fact]
        public void Aim_Penalty_HasTheDesignNumbers()
        {
            var pose = GameCameraFraming.AimPose(PitchGeometry.PenaltySpot);
            Assert.InRange(pose.Position.Z - PitchGeometry.PenaltySpotDistance, 2.5f, 3.5f);
            Assert.InRange(pose.Position.Y, 1.6f, 2.0f);
            Assert.Equal(0f, pose.Position.X, 3);
            Vector3 vp = GameCameraFraming.ViewportPoint(pose, BallCentre(PitchGeometry.PenaltySpot), Aspect);
            Assert.InRange(vp.Y, 0.15f, 0.34f); // lower third
        }

        [Theory]
        [MemberData(nameof(AimBallPositions))]
        public void Aim_StaysInsideStadiumBounds(string id, Vector3 ball)
        {
            var pose = GameCameraFraming.AimPose(ball);
            Assert.True(GameCameraBounds.Default.Contains(pose.Position), $"{id}: {pose.Position} outside the bounds");
        }

        [Fact]
        public void Aim_TightBounds_ShortensDistance_StaysBehindBall()
        {
            var tight = GameCameraBounds.ForStadium(0.5f, 0.5f);
            foreach (var ball in new[]
                     {
                         SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.PositiveX),
                         SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.NegativeX),
                         new Vector3(33.5f, 0f, 15f),
                     })
            {
                var pose = GameCameraFraming.AimPose(ball, Settings, tight);
                Assert.True(tight.Contains(pose.Position), $"{ball}: {pose.Position} outside tight bounds");
                Vector3 toCamera = pose.Position - ball;
                toCamera.Y = 0f;
                Assert.True(Vector3.Dot(toCamera, GameCameraFraming.AimAxis(ball)) < 0f, $"{ball}: not behind the ball");
                Assert.True(GameCameraFraming.IsInView(pose, BallCentre(ball), Aspect), $"{ball}: ball out of frame");
            }
        }

        [Fact]
        public void Aim_WhenClamped_IsHigherThanUnclamped()
        {
            var ball = SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.PositiveX);
            var free = GameCameraFraming.AimPose(ball);
            var tight = GameCameraFraming.AimPose(ball, Settings, GameCameraBounds.ForStadium(0.5f, 0.5f));
            Assert.True(tight.Position.Y > free.Position.Y);
        }

        [Fact]
        public void Bounds_Clamp_KeepsPointsInside()
        {
            var b = GameCameraBounds.Default;
            var p = b.Clamp(new Vector3(100f, -5f, -50f));
            Assert.True(b.Contains(p));
            Assert.Equal(b.MaxX, p.X);
            Assert.Equal(b.MinY, p.Y);
            Assert.Equal(b.MinZ, p.Z);
        }

        [Fact]
        public void Flight_NeverEntersTheGoal_AndStaysInBounds()
        {
            var axis = GameCameraFraming.AimAxis(PitchGeometry.PenaltySpot);
            foreach (var ball in new[]
                     {
                         new Vector3(0f, 1f, 5f), new Vector3(2f, 1.5f, 0.5f), new Vector3(3f, 1.2f, -1.5f),
                         new Vector3(-6f, 3f, -3f), new Vector3(0f, 0.11f, -1.9f),
                     })
            {
                var pose = GameCameraFraming.FlightPose(ball, axis);
                Assert.True(pose.Position.Z >= Settings.FlightMinZ - 1e-4f, $"{ball}: camera at {pose.Position}");
                Assert.True(GameCameraBounds.Default.Contains(pose.Position));
                Assert.True(GameCameraFraming.IsInView(pose, ball, Aspect), $"{ball}: ball out of frame");
            }
        }

        [Fact]
        public void Flight_FollowsFromBehind_WithDampedHeight()
        {
            var kick = new Vector3(-3f, 0f, 25f);
            var axis = GameCameraFraming.AimAxis(kick);
            var low = new Vector3(-2f, 0.11f, 18f);
            var high = new Vector3(-2f, 1.11f, 18f);
            var a = GameCameraFraming.FlightPose(low, axis);
            var b = GameCameraFraming.FlightPose(high, axis);
            Assert.True(Vector3.Dot(a.Position - low, axis) < -Settings.FlightDistance + 0.01f);
            Assert.InRange(b.Position.Y - a.Position.Y, 0f, 0.4f); // 1 m bounce → ≤ 0.35 m camera
            Assert.True(GameCameraFraming.IsInView(a, GameCameraFraming.GoalCentre, Aspect), "goal out of frame");
        }

        [Fact]
        public void Flight_Corner_StaysOutsideTheGoalFrame()
        {
            var kick = SetPieceRules.DefaultKickPosition(SetPieceType.Corner, CornerSide.PositiveX);
            var axis = GameCameraFraming.AimAxis(kick);
            for (float x = 30f; x >= -2f; x -= 1f)
            {
                var ball = new Vector3(x, 2f, 1f + 0.05f * x);
                var pose = GameCameraFraming.FlightPose(ball, axis);
                bool insideGoal = MathF.Abs(pose.Position.X) < PitchGeometry.GoalWidth / 2f + 0.3f &&
                                  pose.Position.Z < 0.3f && pose.Position.Y < PitchGeometry.GoalHeight + 0.3f;
                Assert.False(insideGoal, $"camera at {pose.Position} inside the goal");
                Assert.True(GameCameraBounds.Default.Contains(pose.Position));
            }
        }

        [Theory]
        [InlineData(0.05f, 0.9f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(0.95f, 0.1f)]
        [InlineData(0.3f, 0.2f)]
        public void Goal_IsOutsideTheNet_AndSeesTheEntryPoint(float u, float v)
        {
            var pose = GameCameraFraming.GoalPose(new Vector2(u, v));
            var p = pose.Position;
            bool insideGoalVolume = MathF.Abs(p.X) < PitchGeometry.GoalWidth / 2f + 0.5f &&
                                    p.Z > -PitchGeometry.GoalDepthBottom - 0.5f && p.Z < 0.5f;
            Assert.False(insideGoalVolume, $"goal camera at {p}");
            Assert.True(GameCameraBounds.Default.Contains(p));
            Assert.Equal(u >= 0.5f ? 1f : -1f, MathF.Sign(p.X));
            Vector3 entry = PitchGeometry.GoalMouthPoint(u, v);
            Assert.True(GameCameraFraming.IsInView(pose, entry, Aspect, 0.05f), "entry point out of frame");
            Assert.True(GameCameraFraming.IsInView(pose, new Vector3(entry.X, entry.Y * 0.8f, -1f), Aspect, 0.05f),
                "back of the net out of frame");
        }

        [Fact]
        public void Goal_NonFiniteUv_FallsBackToCentre()
        {
            var pose = GameCameraFraming.GoalPose(new Vector2(float.NaN, float.PositiveInfinity));
            Assert.True(float.IsFinite(pose.Position.X) && float.IsFinite(pose.Forward.Y));
        }

        [Fact]
        public void Overview_StaysInBounds_AndSeesTheGoal()
        {
            for (float t = 0f; t < 80f; t += 1.7f)
            {
                var pose = GameCameraFraming.OverviewPose(t);
                Assert.True(GameCameraBounds.Default.Contains(pose.Position));
                foreach (var c in GoalMouthCorners)
                    Assert.True(GameCameraFraming.IsInView(pose, c, Aspect, 0.05f), $"t={t}: {c} out of frame");
            }
        }

        [Fact]
        public void Overview_MovesSlowly()
        {
            var a = GameCameraFraming.OverviewPose(10f);
            var b = GameCameraFraming.OverviewPose(10f + 1f / 60f);
            Assert.True(Vector3.Distance(a.Position, b.Position) < 0.05f);
        }

        [Fact]
        public void HorizontalFov_MatchesAspect()
        {
            Assert.Equal(45f, GameCameraFraming.HorizontalFov(45f, 1f), 3);
            Assert.InRange(GameCameraFraming.HorizontalFov(45f, Aspect), 72f, 73.5f);
        }

        [Fact]
        public void Viewport_CentreAndSides()
        {
            var pose = GameCameraPose.LookingAt(Vector3.Zero, new Vector3(0f, 0f, 10f), 60f);
            Vector3 c = GameCameraFraming.ViewportPoint(pose, new Vector3(0f, 0f, 10f), Aspect);
            Assert.Equal(0.5f, c.X, 4);
            Assert.Equal(0.5f, c.Y, 4);
            Vector3 r = GameCameraFraming.ViewportPoint(pose, new Vector3(1f, 1f, 10f), Aspect);
            Assert.True(r.X > 0.5f && r.Y > 0.5f, "+X must be right and +Y up when looking along +Z");
            Assert.False(GameCameraFraming.IsInView(pose, new Vector3(0f, 0f, -1f), Aspect));
        }
    }
}
