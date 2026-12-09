using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    public class BallContactTests
    {
        const float Dt = 1f / 120f;

        static void Run(BallSimulator b, float seconds, float t0 = 0f)
        {
            int n = (int)MathF.Round(seconds / Dt);
            for (int i = 0; i < n; i++) b.Step(Dt, t0 + i * Dt);
        }

        static PhysicsEnvironment Still() => new PhysicsEnvironment { DragMultiplier = 0f };

        [Fact]
        public void GoalFrameMatchesPitchGeometry()
        {
            var g = GoalFrame.Create();
            Assert.Equal(3, g.Shapes.Count);
            float r = PitchGeometry.PostDiameter / 2f;
            // inner faces of the posts at ±GoalWidth/2, underside of the bar at GoalHeight
            Assert.Equal(PitchGeometry.GoalWidth / 2f, g.RightPost.A.X - r, 4);
            Assert.Equal(-PitchGeometry.GoalWidth / 2f, g.LeftPost.A.X + r, 4);
            Assert.Equal(PitchGeometry.GoalHeight, g.Crossbar.A.Y - r, 4);
            Assert.Equal(0f, g.LeftPost.A.Z);
            // A ball centred on any GoalMouthPoint does not touch the frame...
            for (float u = 0; u <= 1; u += 0.25f)
            for (float v = 0; v <= 1; v += 0.25f)
                foreach (var s in g.Shapes)
                    if (s.Intersect(PitchGeometry.GoalMouthPoint(u, v), 0.11f, out _, out float depth))
                        Assert.True(depth < 1e-4f, $"u {u} v {v}: depth {depth}"); // at most grazing
            // ...but one 2 cm further out does.
            Assert.True(g.RightPost.Intersect(PitchGeometry.GoalMouthPoint(1f, 0.5f) + new Vector3(0.02f, 0, 0), 0.11f, out _, out _));
            Assert.True(g.Crossbar.Intersect(PitchGeometry.GoalMouthPoint(0.5f, 1f) + new Vector3(0, 0.02f, 0), 0.11f, out _, out _));
        }

        [Fact]
        public void GoalFrameAddToIsIdempotent()
        {
            var b = new BallSimulator(new BallParams(), Still());
            var g = GoalFrame.Create();
            g.AddTo(b); g.AddTo(b);
            Assert.Equal(3, b.Obstacles.Count);
            g.RemoveFrom(b);
            Assert.Empty(b.Obstacles);
        }

        [Fact]
        public void FastBallDoesNotTunnelThroughPost()
        {
            // 40 m/s moves 0.33 m per step: more than post + ball diameter would allow without the swept test.
            var env = new PhysicsEnvironment { DragMultiplier = 0f, Gravity = Vector3.Zero };
            var b = new BallSimulator(new BallParams(), env);
            GoalFrame.Create().AddTo(b);
            float x = PitchGeometry.GoalWidth / 2f + 0.06f;
            for (int offset = 0; offset < 12; offset++)
            {
                b.Place(new Vector3(x, 1.2f, 3f + offset * 0.0277f));
                b.Kick(new Vector3(0, 0, -40f), Vector3.Zero);
                Run(b, 0.3f);
                Assert.True(b.State.Velocity.Z > 0f, $"offset {offset}: ball went through the post (z = {b.State.Position.Z})");
                Assert.True(b.State.Position.Z > 0f);
            }
        }

        [Fact]
        public void CrossbarHitDeflectsDownOrUp()
        {
            var env = new PhysicsEnvironment { DragMultiplier = 0f, Gravity = Vector3.Zero };
            var b = new BallSimulator(new BallParams(), env);
            var g = GoalFrame.Create();
            g.AddTo(b);
            float barY = g.Crossbar.A.Y;
            // hit the lower half of the bar → goes down (and back out)
            b.Place(new Vector3(0, barY - 0.08f, 2f));
            b.Kick(new Vector3(0, 0, -25f), Vector3.Zero);
            bool bounced = false;
            b.Bounced += (_, n, s) => { bounced = true; Assert.True(s > 10f); };
            Run(b, 0.2f);
            Assert.True(bounced);
            Assert.True(b.State.Velocity.Y < -5f);
        }

        [Fact]
        public void BackSpinChecksTheBallTopSpinRunsOn()
        {
            float RunOn(float spinX)
            {
                var b = new BallSimulator(new BallParams(), Still());
                b.Place(new Vector3(0, 1.5f, 0));
                // moving +Z; ω along +X is top spin (contact point moves backward), −X back spin
                b.Kick(new Vector3(0, -8f, 5f), new Vector3(spinX, 0, 0));
                Vector3 after = default; bool done = false;
                b.Bounced += (_, __, ___) => { if (!done) { done = true; after = b.State.Velocity; } };
                Run(b, 0.5f);
                Assert.True(done);
                return after.Z;
            }
            float top = RunOn(120f), none = RunOn(0f), back = RunOn(-120f);
            Assert.True(back < none && none < top, $"back {back}, none {none}, top {top}");
        }

        [Fact]
        public void SkiddingBallStartsRollingAtShellRatio()
        {
            // A thin shell (I = 2/3 m r²) kicked flat without spin ends up rolling at v0 · (1/m)/(1/m + r²/I) = 3/5 v0
            // (before rolling resistance acts).
            var p = new BallParams { RollingResistance = 0f };
            var b = new BallSimulator(p, Still());
            b.Place(new Vector3(0, p.Radius, 0));
            b.Kick(new Vector3(0, 0, 10f), Vector3.Zero);
            Run(b, 0.1f);
            Assert.True(b.OnGround);
            Assert.False(b.Rolling);
            Run(b, 3f, 0.1f);
            Assert.True(b.Rolling);
            Assert.InRange(b.State.Velocity.Z, 5.8f, 6.2f);
            // rolling without slipping: ω = n × v / r
            Vector3 expected = Vector3.Cross(Vector3.UnitY, b.State.Velocity) / p.Radius;
            Assert.True(Vector3.Distance(expected, b.State.AngularVelocity) < 0.5f);
        }

        [Fact]
        public void SpinAboutVerticalDecaysOnTheGrass()
        {
            var b = new BallSimulator(new BallParams(), Still());
            b.Place(new Vector3(0, 0.11f, 0));
            b.Kick(Vector3.Zero, new Vector3(0, 30f, 0));
            Run(b, 2f);
            Assert.True(b.State.AngularVelocity.Y < 30f * MathF.Exp(-1.5f * 2f) * 1.05f);
        }

        [Fact]
        public void MovingCapsuleKicksTheBall()
        {
            // A "foot" capsule sweeping into a resting ball transfers momentum through SurfaceVelocity.
            var env = new PhysicsEnvironment { DragMultiplier = 0f, Gravity = Vector3.Zero };
            var b = new BallSimulator(new BallParams(), env);
            var foot = new CapsuleShape
            {
                A = new Vector3(-0.1f, 0.5f, -0.1f), B = new Vector3(0.1f, 0.5f, -0.1f), Radius = 0.05f,
                VelocityA = new Vector3(0, 0, 10f), VelocityB = new Vector3(0, 0, 10f),
            };
            b.Obstacles.Add(foot);
            b.Place(new Vector3(0, 0.5f, 0.055f)); // touching
            b.Step(Dt, 0f);
            Assert.True(b.State.Velocity.Z > 15f, $"vz = {b.State.Velocity.Z}"); // ≈ (1 + e) · 10
        }

        [Fact]
        public void PreviousStateTracksSteps()
        {
            var b = new BallSimulator(new BallParams(), Still());
            b.Place(new Vector3(0, 2, 0));
            Assert.Equal(b.State.Position, b.PreviousState.Position);
            b.Step(Dt, 0);
            Vector3 before = b.State.Position;
            b.Step(Dt, Dt);
            Assert.Equal(before, b.PreviousState.Position);
            Assert.NotEqual(before, b.State.Position);
        }

        [Fact]
        public void ReplayRoundTrip()
        {
            var b = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            b.Place(new Vector3(1, 1, 5));
            b.Kick(new Vector3(3, 5, 10), new Vector3(1, 20, 0));
            Run(b, 0.3f);
            var buf = new float[b.StateSize];
            b.WriteState(buf);
            var c = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            c.ReadState(buf);
            Assert.Equal(b.State.Position, c.State.Position);
            Assert.Equal(b.State.AngularVelocity, c.State.AngularVelocity);
            Assert.Equal(c.State.Position, c.Shape.Center);
        }

        [Fact]
        public void ForceBreakdownMatchesTheory()
        {
            var p = new BallParams();
            var env = new PhysicsEnvironment();
            var s = new BallState(new Vector3(0, 1, 0)) { Velocity = new Vector3(0, 0, 25f), AngularVelocity = new Vector3(0, 50f, 0) };
            var f = BallSimulator.ComputeForces(s, 0f, p, env);
            Assert.Equal(-9.81f * p.Mass, f.Gravity.Y, 4);
            float drag = 0.5f * env.AirDensity * p.DragCoefficient * p.CrossSectionArea * 625f;
            Assert.Equal(-drag, f.Drag.Z, 3);
            Assert.True(f.Magnus.X > 0.5f && MathF.Abs(f.Magnus.Y) < 1e-4f, $"Magnus {f.Magnus}"); // ω=+Y, v=+Z → +X
        }
    }
}
