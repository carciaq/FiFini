using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;
using Xunit;

namespace Fifini.Core.Tests
{
    public class BallTests
    {
        const float Dt = 1f / 120f;

        static void Run(BallSimulator b, float seconds) { for (float t = 0; t < seconds; t += Dt) b.Step(Dt, t); }

        [Fact]
        public void DroppedBallBouncesToAboutESquaredHeight()
        {
            var env = new PhysicsEnvironment { DragMultiplier = 0f };
            var b = new BallSimulator(new BallParams(), env);
            float h = 2f;
            b.Place(new Vector3(0, h + b.Params.Radius, 5));
            float peak = 0f; bool bounced = false;
            b.Bounced += (_, __, ___) => bounced = true;
            for (float t = 0; t < 2.2f; t += Dt)
            {
                b.Step(Dt, t);
                if (bounced) peak = System.MathF.Max(peak, b.State.Position.Y - b.Params.Radius);
            }
            float e = b.Params.GroundRestitution;
            Assert.InRange(peak, e * e * h * 0.85f, e * e * h * 1.1f);
        }

        [Fact]
        public void DragShortensRange()
        {
            float RangeWith(float drag)
            {
                var env = new PhysicsEnvironment { DragMultiplier = drag };
                var b = new BallSimulator(new BallParams(), env);
                b.Place(new Vector3(0, 0.11f, 0));
                b.Kick(new Vector3(0, 12, 20), Vector3.Zero);
                float x = 0; bool landed = false;
                b.Bounced += (p, n, s) => { if (!landed) { landed = true; x = p.Z; } };
                Run(b, 4f);
                return x;
            }
            float vacuum = RangeWith(0f), air = RangeWith(1f);
            Assert.InRange(vacuum, 47f, 50f); // 2·vx·vy/g = 48.9
            Assert.True(air < vacuum * 0.9f);
        }

        [Fact]
        public void MagnusCurvesTheBallSideways()
        {
            var env = new PhysicsEnvironment();
            var b = new BallSimulator(new BallParams(), env);
            b.Place(new Vector3(0, 0.11f, 0));
            b.Kick(new Vector3(0, 6, 25), new Vector3(0, 60, 0));
            Run(b, 0.9f);
            Assert.True(b.State.Position.X > 0.8f, $"ω=+Y, v=+Z → curve toward +X, got {b.State.Position.X}");
        }

        [Fact]
        public void BallHitsPostAndBouncesBack()
        {
            var env = new PhysicsEnvironment { DragMultiplier = 0f, Gravity = Vector3.Zero };
            var b = new BallSimulator(new BallParams(), env);
            b.Obstacles.Add(new CapsuleShape { A = new Vector3(0, 0, 0), B = new Vector3(0, 2.44f, 0), Radius = 0.06f });
            b.Place(new Vector3(0, 1, 3));
            b.Kick(new Vector3(0, 0, -20), Vector3.Zero);
            Run(b, 0.5f);
            Assert.True(b.State.Velocity.Z > 10f);
        }

        [Fact]
        public void RollingBallStopsEventually()
        {
            var b = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            b.Place(new Vector3(0, 0.11f, 0));
            b.Kick(new Vector3(0, 0, 8), Vector3.Zero);
            Run(b, 20f);
            Assert.True(b.State.Velocity.Length() < 0.01f);
            Assert.True(b.State.Position.Z > 10f);
        }

        [Fact]
        public void BallisticSolverHitsTargetInVacuum()
        {
            var env = new PhysicsEnvironment { DragMultiplier = 0f };
            var p = new BallParams();
            var req = new ShotRequest
            {
                Start = PitchGeometry.PenaltySpot + new Vector3(0, p.Radius, 0),
                Target = PitchGeometry.GoalMouthPoint(0.9f, 0.8f),
                Speed = 24f,
            };
            var sol = new BallisticShotSolver().Solve(req, p, env);
            var s = new BallState(req.Start) { Velocity = sol.Velocity };
            // find where the ball crosses the goal plane (z = 0), interpolating between steps
            Vector3 crossing = default;
            for (float t = 0; t < sol.FlightTime * 1.5f; t += Dt)
            {
                Vector3 prev = s.Position;
                BallSimulator.StepState(ref s, Dt, t, p, env, out _);
                if (prev.Z > 0f && s.Position.Z <= 0f) { crossing = Vector3.Lerp(prev, s.Position, prev.Z / (prev.Z - s.Position.Z)); break; }
            }
            Assert.True(Vector3.Distance(crossing, req.Target) < 0.1f, $"crossed at {crossing}, target {req.Target}");
        }

        [Fact]
        public void WindPushesTheBall()
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 15f, DirectionDegrees = 90f, Turbulence = 0f }));
            var b = new BallSimulator(new BallParams(), env);
            b.Place(new Vector3(0, 10, 0));
            Run(b, 0.8f);
            Assert.True(b.State.Velocity.X > 0.3f);
        }
        [Fact]
        public void ReadStateRenormalizesABlendedOrientation()
        {
            var b = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            var buf = new float[b.StateSize];
            b.Place(new Vector3(0, 0.11f, 5));
            b.State.Orientation = Quaternion.Normalize(new Quaternion(0.3f, 0.2f, 0.1f, 0.9f));
            b.WriteState(buf);
            for (int i = 9; i < 13; i++) buf[i] *= 0.6f;          // what a blend of two nearby frames can produce
            b.ReadState(buf);
            Assert.Equal(1f, b.State.Orientation.Length(), 4);

            var before = b.State.Orientation;
            for (int i = 9; i < 13; i++) buf[i] = 0f;             // blend of opposite-sign frames cancels out
            b.ReadState(buf);
            Assert.Equal(before, b.State.Orientation);
        }
    }
}
