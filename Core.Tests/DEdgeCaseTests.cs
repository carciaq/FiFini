using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Time;
using Fifini.Core.Wind;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>Stage D robustness: every edge case must stay finite and every set piece must reach Result.</summary>
    public class DEdgeCaseTests
    {
        const float Dt = 1f / 120f;
        readonly ITestOutputHelper _out;

        public DEdgeCaseTests(ITestOutputHelper output) => _out = output;

        sealed class Counter : ISimulated
        {
            public int Steps;
            public void Step(float dt, float time) => Steps++;
        }

        sealed class RecordingObserver : ISimStepObserver
        {
            public readonly List<string> Calls = new List<string>();
            public void BeforeStep(ISimulated s) => Calls.Add("before");
            public void AfterStep(ISimulated s) => Calls.Add("after");
        }

        // ---------------------------------------------------------------- clock

        [Fact]
        public void NonFiniteDeltaOrTimeScaleNeverFreezesTheClock()
        {
            var clock = new SimClock(Dt);
            var c = new Counter();
            clock.Register(c);
            Assert.Equal(0, clock.Advance(float.NaN));
            Assert.Equal(0, clock.Advance(float.PositiveInfinity));
            Assert.Equal(0, clock.Advance(-1f));
            clock.TimeScale = float.NaN;
            Assert.Equal(0, clock.Advance(1f / 60f));
            clock.TimeScale = float.PositiveInfinity;
            Assert.Equal(0, clock.Advance(1f / 60f));
            clock.TimeScale = 1f;
            Assert.Equal(2, clock.Advance(1f / 60f));
            Assert.True(float.IsFinite(clock.Time));
            Assert.True(float.IsFinite(clock.Alpha));
        }

        [Fact]
        public void HitchIsCappedAndTheBacklogIsDropped()
        {
            var clock = new SimClock(Dt, maxStepsPerAdvance: 8);
            Assert.Equal(8, clock.Advance(5f));          // a 5 s hitch: 8 steps, not 600
            Assert.True(clock.DroppedSteps > 500);
            Assert.Equal(2, clock.Advance(1f / 60f));    // no spiral of death afterwards
        }

        [Fact]
        public void MaxStepsCannotStallTheClock()
        {
            var clock = new SimClock(Dt, maxStepsPerAdvance: 0);
            Assert.Equal(1, clock.MaxStepsPerAdvance);
            clock.MaxStepsPerAdvance = -5;
            Assert.Equal(1, clock.MaxStepsPerAdvance);
            Assert.Equal(1, clock.Advance(1f));
        }

        [Theory]
        [InlineData(1e-4f)]
        [InlineData(0.05f)]
        [InlineData(1f)]
        [InlineData(1000f)]
        public void ExtremeSlowMotionFactorsStayFinite(float scale)
        {
            var clock = new SimClock(Dt) { TimeScale = scale };
            int steps = 0;
            for (int f = 0; f < 600; f++) steps += clock.Advance(1f / 60f);
            Assert.True(float.IsFinite(clock.Time));
            Assert.InRange(steps, 0, 600 * clock.MaxStepsPerAdvance);
            if (scale <= 1f) Assert.InRange(clock.Time, 10f * scale - 2 * Dt, 10f * scale + 2 * Dt);
        }

        [Fact]
        public void StepObserverWrapsEverySystemStep()
        {
            var clock = new SimClock(Dt);
            var obs = new RecordingObserver();
            clock.StepObserver = obs;
            clock.Register(new Counter());
            clock.Register(new Counter());
            clock.StepOnce();
            Assert.Equal(new[] { "before", "after", "before", "after" }, obs.Calls.ToArray());
        }

        // ---------------------------------------------------------------- ball

        [Fact]
        public void NaNInTheBallStateIsRecoveredNotPropagated()
        {
            var ball = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            ball.Place(new Vector3(1f, 0.11f, 10f));
            ball.Step(Dt, 0f);
            ball.State.Velocity = new Vector3(float.NaN, 0f, 0f);
            ball.Step(Dt, Dt);
            Assert.Equal(1, ball.RecoveryCount);
            Assert.True(VectorUtil.IsFinite(ball.State.Position));
            Assert.True(VectorUtil.IsFinite(ball.State.Velocity));
            Assert.True(VectorUtil.IsFinite(ball.Shape.Center));
            Assert.InRange(Vector3.Distance(ball.State.Position, new Vector3(1f, 0.11f, 10f)), 0f, 0.05f);

            ball.Kick(new Vector3(0f, float.PositiveInfinity, 0f), Vector3.Zero);
            ball.Step(Dt, 2 * Dt);
            Assert.Equal(2, ball.RecoveryCount);
            Assert.True(VectorUtil.IsFinite(ball.State.Position));
        }

        [Fact]
        public void NonFiniteStepDurationIsIgnored()
        {
            var ball = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            ball.Place(new Vector3(0f, 1f, 5f));
            ball.Step(float.NaN, 0f);
            ball.Step(0f, 0f);
            Assert.Equal(new Vector3(0f, 1f, 5f), ball.State.Position);
        }

        static CapsuleShape Crossbar(GoalFrame frame)
        {
            CapsuleShape best = null;
            foreach (var s in frame.Shapes)
                if (s is CapsuleShape c && (best == null || c.A.Y + c.B.Y > best.A.Y + best.B.Y)) best = c;
            return best;
        }

        static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = System.Math.Clamp(Vector3.Dot(p - a, ab) / MathF.Max(1e-9f, ab.LengthSquared()), 0f, 1f);
            return Vector3.Distance(p, a + ab * t);
        }

        [Theory]
        [InlineData(0f, 0f)]       // dead centre on top of the bar
        [InlineData(0f, 0.03f)]    // slightly toward the pitch: rolls off forward
        [InlineData(2.5f, -0.03f)] // slightly behind: rolls into the net side
        public void BallRestingOnTheCrossbarStaysFiniteAndOutsideTheBar(float x, float zOffset)
        {
            var env = new PhysicsEnvironment();
            var frame = GoalFrame.Create();
            var ball = new BallSimulator(new BallParams(), env);
            frame.AddTo(ball);
            var bar = Crossbar(frame);
            float r = ball.Params.Radius;
            Vector3 mid = (bar.A + bar.B) * 0.5f;
            ball.Place(new Vector3(x, mid.Y + bar.Radius + r + 0.002f, mid.Z + zOffset));

            float minClearance = float.MaxValue;
            for (int i = 0; i < 600; i++)
            {
                ball.Step(Dt, i * Dt);
                Assert.True(VectorUtil.IsFinite(ball.State.Position));
                minClearance = MathF.Min(minClearance, DistanceToSegment(ball.State.Position, bar.A, bar.B) - bar.Radius - r);
            }
            _out.WriteLine($"x={x} dz={zOffset}: final {ball.State.Position}, min clearance {minClearance:F4} m");
            Assert.Equal(0, ball.RecoveryCount);
            Assert.True(minClearance > -0.02f, $"ball sank into the crossbar by {-minClearance} m");
        }

        [Fact]
        public void BallDrivenIntoTheGoalCornerStaysInTheGoal()
        {
            var env = new PhysicsEnvironment();
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            for (int i = 0; i < 240; i++) net.Step(Dt, i * Dt);
            var ball = new BallSimulator(new BallParams(), env);
            GoalFrame.Create().AddTo(ball);
            float half = PitchGeometry.GoalWidth / 2f;
            ball.Place(new Vector3(half - 0.6f, 0.11f, 1.5f));
            ball.Kick(new Vector3(6f, 0.5f, -18f), Vector3.Zero);   // into the bottom corner, against the post
            using var coupling = new ClothBallCoupling(net, ball);
            for (int i = 0; i < 480; i++)
            {
                float t = 2f + i * Dt;
                ball.Step(Dt, t);
                net.Step(Dt, t);
                Assert.True(VectorUtil.IsFinite(ball.State.Position));
            }
            var p = ball.State.Position;
            _out.WriteLine($"corner shot final {p}");
            float r = ball.Params.Radius;
            Assert.Equal(0, net.RecoveryCount);
            Assert.True(p.Z > -(PitchGeometry.GoalDepthBottom + r + 0.05f), $"ball left through the back: {p}");
            Assert.True(MathF.Abs(p.X) < half + 0.6f, $"ball left through the side: {p}");
        }

        [Theory]
        [InlineData(35f)]
        [InlineData(45f)]
        public void FastShotDoesNotTunnelThroughTheNet(float speed)
        {
            var env = new PhysicsEnvironment();
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            for (int i = 0; i < 240; i++) net.Step(Dt, i * Dt);
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(0.5f, 1.2f, 1.0f));
            ball.Kick(new Vector3(0f, 0f, -speed), Vector3.Zero);
            using var coupling = new ClothBallCoupling(net, ball);
            float minZ = float.MaxValue;
            for (int i = 0; i < 300; i++)
            {
                float t = 2f + i * Dt;
                ball.Step(Dt, t);
                net.Step(Dt, t);
                minZ = MathF.Min(minZ, ball.State.Position.Z);
                Assert.True(VectorUtil.IsFinite(ball.State.Position));
            }
            _out.WriteLine($"{speed} m/s: deepest z {minZ:F3}, final {ball.State.Position}");
            float r = ball.Params.Radius;
            Assert.True(minZ > -(PitchGeometry.GoalDepthBottom + r + 0.1f), $"tunnelled: deepest z {minZ}");
        }

        // ---------------------------------------------------------------- cloth extremes

        [Theory]
        [InlineData(0f, 0.0f)]
        [InlineData(0f, 1.0f)]
        [InlineData(40f, 0.0f)]
        [InlineData(40f, 0.02f)]
        [InlineData(40f, 1.0f)]
        public void FlagStaysFiniteInExtremeWindAndStiffness(float wind, float stiffness)
        {
            var ws = new WindSettings { Speed = wind, Turbulence = 1f, DirectionDegrees = 30f };
            var env = new PhysicsEnvironment(new NoiseWindField(ws));
            var preset = ClothPresets.NylonFlag();
            preset.StructuralStiffness = stiffness;
            preset.ShearStiffness = stiffness;
            preset.BendStiffness = stiffness;
            var flag = ClothLayouts.CreateCornerFlag("flag", PitchGeometry.CornerPositiveX, 1.5f, 0.02f, 0.5f, 0.4f, 12, 10,
                                                     new Vector3(-1, 0, 1), preset, env);
            for (int i = 0; i < 720; i++)
            {
                flag.Step(Dt, i * Dt);
            }
            foreach (var p in flag.Positions)
            {
                Assert.True(VectorUtil.IsFinite(p));
                Assert.True(Vector3.Distance(p, PitchGeometry.CornerPositiveX) < 6f, $"particle flew away: {p}");
            }
            _out.WriteLine($"wind {wind} stiffness {stiffness}: recoveries {flag.RecoveryCount}");
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(40f)]
        public void NetStaysFiniteInExtremeWind(float wind)
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = wind, Turbulence = 1f }));
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            for (int i = 0; i < 480; i++) net.Step(Dt, i * Dt);
            foreach (var p in net.Positions) Assert.True(VectorUtil.IsFinite(p));
            Assert.Equal(0, net.RecoveryCount);
        }

        [Theory]
        [InlineData(0.3f)]
        [InlineData(1f)]
        [InlineData(3f)]
        public void IterationScaleKeepsTheClothStable(float scale)
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 12f, Turbulence = 0.6f }));
            var flag = ClothLayouts.CreateCornerFlag("flag", PitchGeometry.CornerPositiveX, 1.5f, 0.02f, 0.5f, 0.4f, 12, 10,
                                                     new Vector3(-1, 0, 1), ClothPresets.NylonFlag(), env);
            flag.IterationScale = scale;
            for (int i = 0; i < 360; i++) flag.Step(Dt, i * Dt);
            foreach (var p in flag.Positions) Assert.True(VectorUtil.IsFinite(p));
            Assert.Equal(0, flag.RecoveryCount);
        }

        // ---------------------------------------------------------------- replay

        static (ReplayPlayback playback, FakeReplayable a, List<IReplayable> list) Recorded(int frames)
        {
            var a = new FakeReplayable("a", 3);
            var list = new List<IReplayable> { a };
            var rec = new ReplayRecorder(64);
            for (int f = 0; f < frames; f++)
            {
                a.Set(f);
                rec.Record(list, f * 0.1f);
            }
            return (new ReplayPlayback(rec), a, list);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(10)]
        [InlineData(200)]   // more than the capacity: the buffer wrapped
        public void ReplaySeeksToTheFirstAndLastFrameAndBeyond(int frames)
        {
            var (pb, a, list) = Recorded(frames);
            var rec = pb.Recorder;
            Assert.True(pb.Enter(list, rec.OldestTime, play: false));

            pb.SeekTo(list, float.NegativeInfinity);
            Assert.Equal(rec.OldestTime, pb.Cursor);
            pb.SeekTo(list, -1000f);
            Assert.Equal(rec.OldestTime, pb.Cursor);
            Assert.Equal(frames - System.Math.Min(frames, 64), a.Values[0]);

            pb.SeekTo(list, 1e6f);
            Assert.Equal(rec.NewestTime, pb.Cursor);
            Assert.Equal(frames - 1, a.Values[0]);

            pb.SeekTo(list, float.NaN);
            Assert.True(float.IsFinite(pb.Cursor));
            pb.SeekNormalized(list, 0f);
            pb.SeekNormalized(list, 1f);
            pb.StepFrames(list, 10000);
            pb.StepFrames(list, -10000);
            Assert.Equal(rec.OldestTime, pb.Cursor);
            pb.Playing = true;
            for (int i = 0; i < 100; i++) pb.Advance(list, 0.1f);
            foreach (var v in a.Values) Assert.True(float.IsFinite(v));
            pb.Exit(list);
            Assert.Equal(frames - 1, a.Values[0]);
        }

        // ---------------------------------------------------------------- set pieces

        static void Run(SetPieceSequence seq, ref float t, float seconds)
        {
            int n = (int)(seconds / Dt);
            for (int i = 0; i < n; i++) { t += Dt; seq.Step(Dt, t); }
        }

        [Fact]
        public void SetPieceCancelledMidFlightThenRestartedReachesResult()
        {
            var seq = new SetPieceSequence();
            var tracker = new ShotOutcomeTracker();
            seq.TimeoutOutcome = () => tracker.Finish();
            var results = new List<ShotOutcome>();
            seq.ResultReached += (o, _) => results.Add(o);
            float t = 0f;

            seq.RequestKick(t);
            seq.NotifyContact(t);
            tracker.Begin(null, null, 0.11f);
            Run(seq, ref t, 0.5f);
            Assert.Equal(SequencePhase.Flight, seq.Phase);
            seq.Reset(t);                         // cancelled mid-flight
            Assert.Equal(SequencePhase.Setup, seq.Phase);
            Assert.Empty(results);

            seq.RequestKick(t);                   // restarted; the kicker never reports contact this time
            tracker.Begin(null, null, 0.11f);
            Run(seq, ref t, seq.RunUpTimeout + seq.MaxFlightTime + 0.5f);
            Assert.Single(results);
            Assert.NotEqual(ShotOutcome.None, results[0]);
            Assert.True(seq.Phase == SequencePhase.Result || seq.Phase == SequencePhase.Replay);
        }

        [Fact]
        public void BallLodgedOnTheFrameStillReachesResult()
        {
            // The tracker never decides (ball resting on the bar: not on the ground, not moving away):
            // the flight timeout must still end the kick.
            var seq = new SetPieceSequence();
            var tracker = new ShotOutcomeTracker();
            seq.TimeoutOutcome = () => tracker.Finish();
            tracker.Begin(null, null, 0.11f);
            float t = 0f;
            seq.RequestKick(t);
            seq.NotifyContact(t);
            var stuck = new Vector3(0f, PitchGeometry.GoalHeight + 0.2f, 0f);
            int n = (int)((seq.MaxFlightTime + 1f) / Dt);
            for (int i = 0; i < n && seq.Phase != SequencePhase.Result; i++)
            {
                t += Dt;
                var o = tracker.Update(stuck, stuck, Vector3.Zero, false);
                if (o != ShotOutcome.None) seq.ReportOutcome(o, t);
                seq.Step(Dt, t);
            }
            Assert.Equal(SequencePhase.Result, seq.Phase);
            Assert.Equal(ShotOutcome.Wide, seq.Outcome);
        }

        [Theory]
        [InlineData(0f, 0.11f, 300f)]     // 300 m away
        [InlineData(0f, 0.11f, 30f)]      // behind the kicker
        [InlineData(0f, -5f, 0f)]         // under the ground
        [InlineData(0f, 40f, 0f)]         // 40 m high
        [InlineData(0f, 0.11f, 11f)]      // the ball's own position
        [InlineData(float.NaN, 1f, 0f)]   // garbage
        public void UnreachableTargetsGiveAFiniteShot(float x, float y, float z)
        {
            var solver = new ShootingShotSolver();
            var p = new BallParams();
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 8f }));
            var sol = solver.Solve(new ShotRequest
            {
                Start = new Vector3(0f, 0.11f, 11f), Target = new Vector3(x, y, z), Speed = 16f, SideSpin = 20f,
            }, p, env);
            _out.WriteLine($"target ({x},{y},{z}): v={sol.Velocity} converged={sol.Converged} miss={sol.MissDistance}");
            Assert.True(VectorUtil.IsFinite(sol.Velocity), $"velocity {sol.Velocity}");
            Assert.True(VectorUtil.IsFinite(sol.AngularVelocity));
            Assert.True(sol.Velocity.Length() < 80f);
            Assert.InRange(sol.Iterations, 0, solver.MaxIterations + 1);
        }
    }
}
