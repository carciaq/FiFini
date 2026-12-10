using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>
    /// The goalkeeper in real shots of the catalog levels: lines drawn all over the goal, flown with the ball simulator in
    /// gusty wind, with the jumping wall, and saved the way <c>SetPieceDirector</c> does it.
    /// </summary>
    public class GameFreeKickKeeperTests
    {
        const float Dt = 1f / 120f, Aspect = 16f / 9f;
        readonly ITestOutputHelper _out;
        public GameFreeKickKeeperTests(ITestOutputHelper output) { _out = output; }

        struct Shot
        {
            public Vector3 Target;
            public ShotOutcome Outcome;
            public bool HitWall;
            public KeeperDecision Plan;
            public bool InZone;
        }

        static ShotSwipe Draw(GameCameraPose cam, Vector3 ball, Vector3 target, float bulge, float duration)
        {
            Vector3 a = GameCameraFraming.ViewportPoint(cam, ball, Aspect), b = GameCameraFraming.ViewportPoint(cam, target, Aspect);
            var from = new Vector2(a.X * Aspect, a.Y);
            Vector2 chord = new Vector2(b.X * Aspect, b.Y) - from, left = new Vector2(-chord.Y, chord.X);
            var swipe = new ShotSwipe();
            for (int i = 0; i < 16; i++)
            {
                float t = i / 15f;
                swipe.Add(new SwipeSample(from + chord * t + left * (4f * bulge * t * (1f - t)), t * duration));
            }
            return swipe;
        }

        static List<Shot> PlayAll(LevelDefinition l)
        {
            var wind = new WindSettings();
            LevelShotTuning.ApplyWind(wind, l);
            var env = new PhysicsEnvironment(new NoiseWindField(wind));
            Vector3 mean = VectorUtil.HeadingToDirection(wind.DirectionDegrees) * wind.Speed;
            var p = new BallParams();
            Vector3 ball = LevelShotTuning.BallCentre(l, p.Radius);
            var cam = GameCameraFraming.LevelAimPose(l, ball);
            var shots = new List<Shot>();
            foreach (float x in new[] { -3.2f, -2.4f, -1.6f, -0.8f, 0f, 0.8f, 1.6f, 2.4f, 3.2f })
            foreach (float y in new[] { 0.4f, 1f, 1.6f, 2.1f })
            foreach (float bulge in new[] { -0.1f, 0f, 0.1f })
            foreach (float duration in new[] { 0.5f, 0.3f, 0.18f })
            {
                var target = new Vector3(x, y, 0f);
                ShotLaunch launch = new DrawnShotSolver().Solve(Draw(cam, ball, target, bulge, duration), cam, Aspect, ball, null, null, p, mean).Launch;
                shots.Add(Play(l, launch, target, p, env, shots.Count));
            }
            return shots;
        }

        static Shot Play(LevelDefinition l, ShotLaunch launch, Vector3 target, BallParams p, PhysicsEnvironment env, int seed)
        {
            float start = (seed % 17) * 1.3f;
            var sim = new BallSimulator(p, env);
            var wall = new FreeKickWall();
            wall.Layout(new Vector3(l.BallPosition.X, 0f, l.BallPosition.Z), l.WallPlayers);
            wall.Attach(sim);
            sim.State = new BallState(LevelShotTuning.BallCentre(l, p.Radius)) { Velocity = launch.Velocity, AngularVelocity = launch.AngularVelocity };
            var tracker = new ShotOutcomeTracker();
            tracker.Begin(null, wall.Shapes, p.Radius);
            sim.Bounced += (point, normal, speed) => tracker.OnBounce(point, normal);

            var brain = new GoalkeeperBrain();
            KeeperDecision plan = brain.Decide(sim.State, p, env, start, l.KeeperSkill, l.KeeperReaction, seed * 7919, Dt);
            bool pending = plan.WillSave, reacted = false;
            var outcome = ShotOutcome.None;
            for (int i = 0; i < 600 && outcome == ShotOutcome.None; i++)
            {
                float t = i * Dt;
                Vector3 prev = sim.State.Position;
                var (jump, speed) = FreeKickWall.JumpProfile(t - 0.05f);
                wall.SetJumpHeight(jump, speed);
                sim.Step(Dt, start + t);
                t += Dt;
                if (tracker.HitWall && !reacted)
                {
                    reacted = true;
                    if (brain.ReactToDeflection(ref plan, sim.State, p, env, start + t, t, l.KeeperSkill, seed * 7919 + 31, Dt))
                        pending = plan.WillSave;
                }
                if (pending && sim.State.Velocity.Z < 0f && sim.State.Position.Z <= brain.LineZ + 0.15f)
                {
                    pending = false;
                    if (brain.CanParry(plan, sim.State.Position)) tracker.NotifySave();
                }
                outcome = tracker.Update(prev, sim.State.Position, sim.State.Velocity, sim.OnGround);
            }
            if (outcome == ShotOutcome.None) outcome = tracker.Finish();
            GoalZone zone = l.Target.Zone;
            return new Shot
            {
                Target = target, Outcome = outcome, HitWall = tracker.HitWall, Plan = plan,
                InZone = zone == null || zone.Contains(GoalZone.ToGoalMouthUv(target, p.Radius)),
            };
        }

        static float SaveShare(IEnumerable<Shot> shots)
        {
            int saved = shots.Count(s => s.Outcome == ShotOutcome.Saved), goals = shots.Count(s => s.Outcome == ShotOutcome.Goal);
            return saved + goals > 0 ? saved / (float)(saved + goals) : 0f;
        }

        static readonly Lazy<List<(LevelDefinition level, List<Shot> shots)>> Played =
            new Lazy<List<(LevelDefinition, List<Shot>)>>(() =>
                LevelCatalog.CreateAll().Where(l => l.Type != SetPieceType.Corner).Select(l => (l, PlayAll(l))).ToList());

        [Fact]
        public void KeeperSavesMostCentralFreeKicksAndManyOthers()
        {
            foreach (var (l, shots) in Played.Value)
            {
                float all = SaveShare(shots), centre = SaveShare(shots.Where(s => MathF.Abs(s.Target.X) < 1.7f)),
                      edge = SaveShare(shots.Where(s => MathF.Abs(s.Target.X) > 2.5f));
                _out.WriteLine($"{l.Id}: saved {all:P0} of the shots on target (centre {centre:P0}, near the posts {edge:P0}); " +
                               $"{shots.Count(s => s.Outcome == ShotOutcome.Blocked)} of {shots.Count} blocked by the wall, " +
                               $"target-zone lines that score {shots.Where(s => s.InZone).Average(s => s.Outcome == ShotOutcome.Goal ? 1f : 0f):P0}");
                if (l.Type != SetPieceType.FreeKick) continue;
                Assert.True(all >= 0.38f, $"{l.Id}: only {all:P0} saved");
                Assert.True(centre >= 0.7f, $"{l.Id}: only {centre:P0} of the central shots saved");
                Assert.True(edge <= 0.6f, $"{l.Id}: {edge:P0} saved by the posts, no way to score");
            }
        }

        [Fact]
        public void EveryLevelCanStillBeScoredIn()
        {
            foreach (var (l, shots) in Played.Value)
            {
                float share = shots.Where(s => s.InZone).Average(s => s.Outcome == ShotOutcome.Goal ? 1f : 0f);
                Assert.True(share >= 0.08f, $"{l.Id}: only {share:P0} of the lines into the target score");
            }
        }

        [Fact]
        public void TheHandsArriveWithTheBall()
        {
            foreach (var (l, shots) in Played.Value)
                foreach (var s in shots)
                {
                    if (s.HitWall || !s.Plan.Crossing.Crosses) continue;
                    Assert.Equal(s.Plan.Crossing.Time, s.Plan.StartDelay + s.Plan.MoveDuration, 2);
                    Assert.True(s.Plan.StartDelay >= l.KeeperReaction - 1e-4f);
                }
        }

        [Fact]
        public void KeeperReactsToADeflectionUnlessAlreadyDiving()
        {
            var brain = new GoalkeeperBrain();
            var p = new BallParams();
            var env = new PhysicsEnvironment();
            var shot = new BallState(new Vector3(0f, 0.11f, 24f)) { Velocity = new Vector3(-2.5f, 6f, -24f) };
            KeeperDecision plan = brain.Decide(shot, p, env, 0f, 1f, 0.2f, 1);
            Assert.True(plan.Crossing.Point.X < -1f && plan.StartDelay > 0.4f);

            // Off the wall at 0.38 s, now going to the other side.
            var off = new BallState(new Vector3(-0.9f, 1.8f, 14.8f)) { Velocity = new Vector3(3.5f, 3f, -18f) };
            KeeperDecision changed = plan;
            Assert.True(brain.ReactToDeflection(ref changed, off, p, env, 0.38f, 0.38f, 1f, 2));
            Assert.True(changed.Crossing.Point.X > 1f, $"{changed.Crossing.Point}");
            Assert.Equal(KeeperAction.DiveRight, changed.Action);
            Assert.True(changed.StartDelay >= 0.38f + brain.DeflectionReaction - 1e-4f);

            KeeperDecision late = plan;
            Assert.False(brain.ReactToDeflection(ref late, off, p, env, 0.9f, plan.StartDelay + 0.01f, 1f, 2));
            Assert.Equal(plan.Action, late.Action);
        }
    }
}
