using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary><see cref="DrawnShotSolver"/>: the ball follows the drawn line; and how the keeper deals with such shots.</summary>
    public class GameDrawnShotTests
    {
        const float Aspect = 16f / 9f;
        readonly ITestOutputHelper _out;
        public GameDrawnShotTests(ITestOutputHelper output) { _out = output; }

        static readonly List<LevelDefinition> Levels = LevelCatalog.CreateAll();
        static LevelDefinition Level(string id) => Levels.Find(l => l.Id == id);
        static Vector3 Ball(LevelDefinition l) => LevelShotTuning.BallCentre(l, 0.11f);

        static Vector2 OnScreen(GameCameraPose cam, Vector3 point)
        {
            Vector3 v = GameCameraFraming.ViewportPoint(cam, point, Aspect);
            return new Vector2(v.X * Aspect, v.Y);
        }

        /// <summary>A line from the ball to where <paramref name="target"/> is on the screen; bulge + = left.</summary>
        static ShotSwipe Draw(GameCameraPose cam, Vector3 ball, Vector3 target, float bulge = 0f, float duration = 0.28f) =>
            Line(OnScreen(cam, ball), OnScreen(cam, target), bulge, duration);

        static ShotSwipe Line(Vector2 from, Vector2 to, float bulge = 0f, float duration = 0.28f)
        {
            Vector2 chord = to - from, left = new Vector2(-chord.Y, chord.X);
            var swipe = new ShotSwipe();
            for (int i = 0; i < 16; i++)
            {
                float t = i / 15f;
                swipe.Add(new SwipeSample(from + chord * t + left * (4f * bulge * t * (1f - t)), t * duration));
            }
            return swipe;
        }

        static DrawnShot Solve(LevelDefinition l, ShotSwipe swipe, Vector3 wind = default, float pan = 0f)
        {
            var mapper = new SwipeShotMapper();
            var model = new ShotLaunchModel();
            LevelShotTuning.Configure(mapper, model, l);
            return new DrawnShotSolver().Solve(swipe, GameCameraFraming.LevelAimPose(l, Ball(l), pan), Aspect, Ball(l), mapper, model, null, wind);
        }

        static Vector3 GoalLine(LevelDefinition l, DrawnShot s)
        {
            Assert.True(LevelShotTuning.TryGoalLineCrossing(s.Launch, Ball(l), null, null, out Vector3 p));
            return p;
        }

        [Theory]
        [InlineData("pen-1")]
        [InlineData("fk-1")]
        [InlineData("fk-3")]
        [InlineData("fk-5")]
        public void TheBallArrivesWhereTheLineEnds(string id)
        {
            var l = Level(id);
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            foreach (float x in new[] { -3.2f, -1.5f, 0f, 1.5f, 3.2f })
                foreach (float y in new[] { 0.4f, 1.2f, 2.1f })
                    foreach (float bulge in new[] { -0.1f, 0f, 0.1f })
                        foreach (float duration in new[] { 0.15f, 0.5f })
                        {
                            var target = new Vector3(x, y, 0f);
                            var s = Solve(l, Draw(cam, Ball(l), target, bulge, duration));
                            Assert.True(Vector3.Distance(s.Target, target) < 0.02f, $"{id} {target}: projected {s.Target}");
                            Assert.True(s.Reached, $"{id} {target} not reached");
                            float miss = Vector3.Distance(GoalLine(l, s), target);
                            Assert.True(miss < 0.15f, $"{id} {target} bulge {bulge} {duration} s: {miss:F2} m off the line");
                        }
        }

        [Theory]
        [InlineData(-35f)]
        [InlineData(-15f)]
        [InlineData(20f)]
        [InlineData(35f)]
        public void TheLineWorksFromEverySideOfAFreeKick(float pan)
        {
            foreach (string id in new[] { "fk-1", "fk-3", "fk-5" })
            {
                var l = Level(id);
                var cam = GameCameraFraming.LevelAimPose(l, Ball(l), pan);
                foreach (var target in new[] { new Vector3(-3f, 1.8f, 0f), new Vector3(0f, 0.6f, 0f), new Vector3(3f, 1.2f, 0f) })
                    foreach (float bulge in new[] { -0.08f, 0f, 0.08f })
                    {
                        var s = Solve(l, Draw(cam, Ball(l), target, bulge), default, pan);
                        float miss = Vector3.Distance(GoalLine(l, s), target);
                        Assert.True(miss < 0.15f, $"{id} pan {pan} {target} bulge {bulge}: {miss:F2} m off the line");
                    }
            }
        }

        [Fact]
        public void TheBallBendsAsDrawn()
        {
            var l = Level("fk-1");
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            foreach (float bulge in new[] { -0.12f, -0.05f, 0.05f, 0.12f })
            {
                var s = Solve(l, Draw(cam, Ball(l), new Vector3(1f, 1.5f, 0f), bulge));
                _out.WriteLine($"drawn {s.DrawnBulge:F3} flown {s.FlightBulge:F3} spin {s.Launch.AngularVelocity.Y:F0}");
                Assert.InRange(s.FlightBulge / bulge, 0.85f, 1.15f);
                Assert.Equal(MathF.Sign(bulge), MathF.Sign(s.Launch.AngularVelocity.Y));
                Assert.Equal(MathF.Sign(bulge), MathF.Sign(s.Intent.Curve));
            }
            var straight = Solve(l, Draw(cam, Ball(l), new Vector3(1f, 1.5f, 0f), 0.005f));
            Assert.Equal(0f, straight.Launch.AngularVelocity.Y, 4);
        }

        [Fact]
        public void ABentPenaltyBendsTheRightWayEvenIfNotAsMuch()
        {
            var l = Level("pen-1");
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            var s = Solve(l, Draw(cam, Ball(l), new Vector3(0f, 1f, 0f), 0.2f));
            Assert.InRange(s.FlightBulge, 0.05f, 0.2f);
            Assert.True(s.Reached);
        }

        [Fact]
        public void ALineOnTheGrassGivesALowShotInThatDirection()
        {
            var l = Level("pen-1");
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            // Ends halfway to the goal, on the way to x = 2 on the goal line.
            var s = Solve(l, Draw(cam, Ball(l), new Vector3(1f, 0.13f, 5.5f)));
            Vector3 p = GoalLine(l, s);
            Assert.Equal(2f, p.X, 1);
            Assert.True(p.Y < 0.5f, $"{p}");
        }

        [Fact]
        public void ALineOverTheBarGoesOver()
        {
            var l = Level("pen-1");
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            Assert.True(GoalLine(l, Solve(l, Draw(cam, Ball(l), new Vector3(0f, 3f, 0f)))).Y > PitchGeometry.GoalHeight);
        }

        [Fact]
        public void FasterDragsShootHarder()
        {
            var l = Level("pen-1");
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            var target = new Vector3(2f, 1f, 0f);
            float slow = Solve(l, Draw(cam, Ball(l), target, 0f, 0.8f)).Launch.Velocity.Length();
            float fast = Solve(l, Draw(cam, Ball(l), target, 0f, 0.12f)).Launch.Velocity.Length();
            Assert.True(fast > slow + 4f, $"{slow} → {fast}");
            Assert.InRange(fast, 18f, 32.01f);
        }

        [Theory]
        [InlineData("cn-1")]
        [InlineData("cn-2")]
        public void ACornerBentIntoTheGoalScores(string id)
        {
            var l = Level(id);
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            float outward = l.Corner == CornerSide.PositiveX ? -1f : 1f;   // bulge away from the goal line
            int goals = 0, total = 0;
            foreach (float bulge in new[] { 0.06f, 0.1f, 0.14f })
                foreach (float z in new[] { -0.6f, -0.3f, 0f })
                {
                    var s = Solve(l, Draw(cam, Ball(l), new Vector3(0f, 1.3f, z), outward * bulge));
                    total++;
                    if (LevelShotTuning.TryGoalLineCrossing(s.Launch, Ball(l), null, null, out Vector3 p) &&
                        LevelShotTuning.InsideGoalMouth(GoalZone.ToGoalMouthUv(p, 0.11f))) goals++;
                }
            _out.WriteLine($"{id}: {goals}/{total}");
            Assert.True(goals >= total * 2 / 3, $"{id}: {goals} of {total}");
        }

        [Fact]
        public void WindStillMovesTheBallButLess()
        {
            var l = Level("fk-5");
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            var wind = new Vector3(5f, 0f, 0f);
            var target = new Vector3(0f, 1f, 0f);
            var env = new PhysicsEnvironment(new Steady(wind));
            float Miss(DrawnShot s)
            {
                Assert.True(LevelShotTuning.TryGoalLineCrossing(s.Launch, Ball(l), null, env, out Vector3 p));
                return p.X;
            }
            float ignored = Miss(Solve(l, Draw(cam, Ball(l), target)));
            float helped = Miss(Solve(l, Draw(cam, Ball(l), target), wind));
            Assert.InRange(helped, 0.2f * ignored, 0.8f * ignored);
        }

        sealed class Steady : Fifini.Core.Wind.IWindField
        {
            readonly Vector3 _v;
            public Steady(Vector3 v) { _v = v; }
            public Vector3 Sample(Vector3 position, float time) => _v;
        }

        [Fact]
        public void OddLinesGiveFiniteShotsTowardTheGoal()
        {
            foreach (var l in Levels)
            {
                Vector2 b = OnScreen(GameCameraFraming.LevelAimPose(l, Ball(l)), Ball(l));
                var swipes = new List<ShotSwipe>
                {
                    null, new ShotSwipe(), Line(b, b), Line(b, b - new Vector2(0f, 0.2f)), Line(b, b + new Vector2(0.8f, 0f)),
                    Line(b, b + new Vector2(-0.8f, 0.01f), 1f), Line(b, b + new Vector2(0f, 5f), 0f, 0f),
                    Line(b, b + new Vector2(0.01f, 0.05f), -3f, 0.01f), Line(b, b + new Vector2(1e6f, 1e6f)),
                };
                foreach (var swipe in swipes)
                {
                    var s = Solve(l, swipe, new Vector3(3f, 0f, 0f));
                    float speed = s.Launch.Velocity.Length();
                    Assert.True(float.IsFinite(speed) && float.IsFinite(s.Launch.AngularVelocity.Length()), l.Id);
                    Assert.InRange(speed, 17.9f, 32.1f);
                    Assert.True(Vector3.Dot(s.Launch.Velocity, GameCameraFraming.AimAxis(Ball(l))) > 0f, l.Id);
                    Assert.True(s.Launch.AngularVelocity.Length() * 0.11f / speed < 0.65f, l.Id);
                }
            }
        }

        [Fact]
        public void SolvingIsDeterministic()
        {
            var l = Level("fk-2");
            var swipe = Draw(GameCameraFraming.LevelAimPose(l, Ball(l)), Ball(l), new Vector3(2f, 1.8f, 0f), 0.07f);
            var solver = new DrawnShotSolver();
            var cam = GameCameraFraming.LevelAimPose(l, Ball(l));
            var a = solver.Solve(swipe, cam, Aspect, Ball(l));
            var b = solver.Solve(swipe, cam, Aspect, Ball(l));
            Assert.Equal(a.Launch.Velocity, b.Launch.Velocity);
            Assert.Equal(a.Launch.AngularVelocity, b.Launch.AngularVelocity);
        }

        // ---------- goalkeeper ----------

        static float SaveChance(LevelDefinition l, float x, float y, float duration)
        {
            var s = Solve(l, Draw(GameCameraFraming.LevelAimPose(l, Ball(l)), Ball(l), new Vector3(x, y, 0f), 0f, duration));
            var state = new BallState(Ball(l)) { Velocity = s.Launch.Velocity, AngularVelocity = s.Launch.AngularVelocity };
            return new GoalkeeperBrain().Decide(state, null, null, 0f, l.KeeperSkill, l.KeeperReaction, 1).SaveProbability;
        }

        [Fact]
        public void EveryKeeperStopsTheEasyShots()
        {
            foreach (var l in Levels)
            {
                if (l.Type == SetPieceType.Corner) continue;
                float sum = 0f; int n = 0;
                foreach (float x in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
                    foreach (float y in new[] { 0.2f, 0.8f, 1.4f })
                        foreach (float duration in new[] { 0.2f, 0.5f })
                        {
                            sum += SaveChance(l, x, y, duration);
                            n++;
                        }
                _out.WriteLine($"{l.Id}: easy shots saved {sum / n:P0}, at the keeper {SaveChance(l, 0f, 0.3f, 0.3f):P0}, " +
                               $"low by the post {SaveChance(l, 3.3f, 0.4f, 0.15f):P0}, top corner {SaveChance(l, -3.3f, 2.1f, 0.15f):P0}");
                Assert.True(sum / n >= 0.7f, $"{l.Id}: only {sum / n:P0} of the easy shots saved");
                Assert.True(SaveChance(l, 0f, 0.3f, 0.3f) >= 0.9f, $"{l.Id}: a low ball straight at the keeper goes in");
            }
        }

        [Fact]
        public void AWellPlacedPenaltyStillScores()
        {
            foreach (string id in new[] { "pen-1", "zn-1" })
            {
                Assert.True(SaveChance(Level(id), 3.3f, 0.4f, 0.15f) < 0.2f);
                Assert.True(SaveChance(Level(id), -3.3f, 2.1f, 0.15f) < 0.1f);
            }
        }

        [Fact]
        public void SaveChanceFallsWithDifficultyAndRisesWithSkill()
        {
            var brain = new GoalkeeperBrain();
            for (float skill = 0.1f; skill < 1f; skill += 0.2f)
                for (float d = 0f; d < 1f; d += 0.1f)
                {
                    Assert.True(brain.SaveChance(skill, d + 0.1f) <= brain.SaveChance(skill, d) + 1e-6f);
                    Assert.True(brain.SaveChance(skill + 0.1f, d) > brain.SaveChance(skill, d));
                }
            Assert.Equal(0f, brain.SaveChance(0f, 0f));
            Assert.Equal(1f, brain.SaveChance(1f, 1f));
            Assert.Equal(0f, brain.SaveChance(1f, 1.01f));
            Assert.Equal(0f, brain.SaveChance(0.5f, float.PositiveInfinity));
        }

        [Fact]
        public void ABeatenKeeperStaysShortOfTheBall()
        {
            var l = Level("pen-1");
            var s = Solve(l, Draw(GameCameraFraming.LevelAimPose(l, Ball(l)), Ball(l), new Vector3(1.4f, 0.8f, 0f), 0f, 0.5f));
            var state = new BallState(Ball(l)) { Velocity = s.Launch.Velocity, AngularVelocity = s.Launch.AngularVelocity };
            bool saved = false, beaten = false;
            for (int seed = 0; seed < 300; seed++)
            {
                var brain = new GoalkeeperBrain();
                var d = brain.Decide(state, null, null, 0f, l.KeeperSkill, l.KeeperReaction, seed);
                Assert.True(d.Reachable);
                float gap = Vector3.Distance(d.Intercept, d.Crossing.Point);
                if (d.WillSave) { saved = true; Assert.True(gap < 0.01f); }
                else { beaten = true; Assert.Equal(brain.BeatenShortfall, gap, 2); }
            }
            Assert.True(saved && beaten);
        }
    }
}
