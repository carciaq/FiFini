using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    public class ClothNetTests
    {
        const float Dt = 1f / 120f;
        readonly ITestOutputHelper _out;

        public ClothNetTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void GoalNetLayoutMatchesRegulationFrame()
        {
            var layout = ClothLayouts.BuildGoalNet();
            var p = layout.Mesh.Positions;
            float r = PitchGeometry.PostDiameter / 2f;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue, maxY = 0f;
            foreach (var v in p)
            {
                minX = MathF.Min(minX, v.X); maxX = MathF.Max(maxX, v.X);
                minZ = MathF.Min(minZ, v.Z); maxZ = MathF.Max(maxZ, v.Z);
                maxY = MathF.Max(maxY, v.Y);
            }
            Assert.Equal(-(PitchGeometry.GoalWidth / 2f + r), minX, 3);
            Assert.Equal(PitchGeometry.GoalWidth / 2f + r, maxX, 3);
            Assert.Equal(PitchGeometry.GoalHeight + r, maxY, 3);
            Assert.Equal(-PitchGeometry.GoalDepthBottom, minZ, 3);
            Assert.Equal(-r, maxZ, 3);

            // Frame pins lie on the posts or the crossbar.
            foreach (int k in layout.FramePins)
            {
                var v = p[k];
                bool onPost = MathF.Abs(MathF.Abs(v.X) - (PitchGeometry.GoalWidth / 2f + r)) < 1e-3f && MathF.Abs(v.Z + r) < 1e-3f;
                bool onBar = MathF.Abs(v.Y - (PitchGeometry.GoalHeight + r)) < 1e-3f && MathF.Abs(v.Z + r) < 1e-3f;
                Assert.True(onPost || onBar, $"frame pin {k} at {v}");
            }
            foreach (int k in layout.GroundPins) Assert.Equal(0f, p[k].Y, 4);
        }

        [Fact]
        public void GoalNetIsOneWeldedSurfaceWithOutwardNormals()
        {
            var layout = ClothLayouts.BuildGoalNet();
            var mesh = layout.Mesh;
            // Every edge is shared by at most two triangles (manifold) and the open boundary is only the goal mouth
            // and the ground: no internal seams left unwelded.
            var edges = new Dictionary<long, int>();
            for (int t = 0; t < mesh.Triangles.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = mesh.Triangles[t + e], b = mesh.Triangles[t + (e + 1) % 3];
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    edges[key] = edges.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            foreach (var kv in edges)
            {
                Assert.InRange(kv.Value, 1, 2);
                if (kv.Value == 1)
                {
                    var pa = mesh.Positions[(int)(kv.Key >> 32)];
                    var pb = mesh.Positions[(int)(kv.Key & 0xFFFFFFFF)];
                    float r = PitchGeometry.PostDiameter / 2f;
                    bool mouth = MathF.Abs(pa.Z + r) < 1e-3f && MathF.Abs(pb.Z + r) < 1e-3f;
                    bool ground = pa.Y < 1e-3f && pb.Y < 1e-3f;
                    Assert.True(mouth || ground, $"open edge {pa} – {pb}");
                }
            }

            var net = ClothLayouts.CreateGoalNet("net", layout, null, new PhysicsEnvironment());
            Vector3 centre = new Vector3(0f, PitchGeometry.GoalHeight / 2f, -PitchGeometry.GoalDepthBottom / 2f);
            int outward = 0, total = 0;
            for (int k = 0; k < net.ParticleCount; k++)
            {
                if (net.Positions[k].Y < 0.05f) continue;
                total++;
                if (Vector3.Dot(net.Normals[k], net.Positions[k] - centre) > 0f) outward++;
            }
            Assert.True(outward > total * 0.95f, $"normals should point out of the goal: {outward}/{total}");
        }

        [Fact]
        public void NetHangsAndSettlesUnderGravity()
        {
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), new PhysicsEnvironment());
            for (int i = 0; i < 600; i++) net.Step(Dt, i * Dt);
            Assert.Equal(0, net.RecoveryCount);
            foreach (var p in net.Positions)
            {
                Assert.True(VectorUtil.IsFinite(p));
                Assert.True(p.Y >= -0.001f, $"net below ground: {p}");
                Assert.True(p.Z <= 0.05f, $"net hangs in front of the goal line: {p}");
            }
            Assert.True(net.TotalKineticEnergy(Dt) < 0.05f, $"net should settle, KE = {net.TotalKineticEnergy(Dt)}");
        }

        static (float minZ, Vector3 finalPos, Vector3 finalVel, float maxImpulse) ShootIntoNet(Vector3 start, Vector3 velocity,
                                                                                              float seconds = 2.5f,
                                                                                              Vector3 spin = default)
        {
            var env = new PhysicsEnvironment();
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            // Let the net settle into its hanging shape first.
            for (int i = 0; i < 240; i++) net.Step(Dt, i * Dt);

            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(start);
            ball.Kick(velocity, spin);
            using var coupling = new ClothBallCoupling(net, ball);

            float minZ = float.MaxValue, maxImpulse = 0f;
            int steps = (int)(seconds / Dt);
            for (int i = 0; i < steps; i++)
            {
                float t = 2f + i * Dt;
                ball.Step(Dt, t);
                net.Step(Dt, t);
                minZ = MathF.Min(minZ, ball.State.Position.Z);
                maxImpulse = MathF.Max(maxImpulse, coupling.LastImpulse.Length());
                Assert.True(VectorUtil.IsFinite(ball.State.Position));
            }
            Assert.Equal(0, net.RecoveryCount);
            return (minZ, ball.State.Position, ball.State.Velocity, maxImpulse);
        }

        [Theory]
        [InlineData(0f, 1.2f)]     // centre of the goal
        [InlineData(2.8f, 0.6f)]   // low, near the right post
        [InlineData(-2.5f, 2.0f)]  // high, under the bar
        [InlineData(0f, 0.3f)]     // low, into the pegged bottom edge
        [InlineData(0f, 0.15f)]    // along the ground
        [InlineData(3.2f, 1.8f)]   // top corner
        [InlineData(0f, 2.2f)]     // just under the bar
        [InlineData(-3.4f, 0.2f)]  // bottom corner
        // Regression: these went through the net when a triangle's side of the ball was judged again every step and
        // flipped while the ball sat deep in the pocket (fixed by remembering the side while in contact).
        [InlineData(0f, 1.21f)]
        [InlineData(0.05f, 1.25f)]
        public void NetStopsA25MetrePerSecondShotWithinTheNetDepth(float x, float y)
        {
            var (minZ, pos, vel, maxImpulse) = ShootIntoNet(new Vector3(x, y, 1.0f), new Vector3(0f, 0f, -25f));
            _out.WriteLine($"x={x} y={y}: deepest z = {minZ:F3}, final pos = {pos}, final vel = {vel}, max impulse = {maxImpulse:F3}");
            float ballRadius = new BallParams().Radius;
            Assert.True(minZ > -(PitchGeometry.GoalDepthBottom + ballRadius), $"ball went through the net: deepest z = {minZ}");
            Assert.True(minZ < -0.5f, $"ball should travel into the net, deepest z = {minZ}");
            Assert.True(pos.Z < 0f && pos.Z > -(PitchGeometry.GoalDepthBottom + ballRadius),
                        $"ball should come to rest inside the goal: {pos}");
            Assert.True(MathF.Abs(pos.X) < PitchGeometry.GoalWidth / 2f + 0.2f, $"ball left the goal sideways: {pos}");
            Assert.True(vel.Length() < 1.5f, $"ball should be stopped by the net: v = {vel}");
            Assert.True(maxImpulse > 0.5f, "the net should push back on the ball");
        }

        static Vector3 RollingSpin(Vector3 velocity, float radius) =>
            Vector3.Cross(Vector3.UnitY, velocity) / radius; // ω = n × v / r for a ball rolling on the ground

        [Theory]
        [InlineData(0f, 0.11f)]
        [InlineData(0f, 0.15f)]
        [InlineData(-2f, 0.11f)]
        public void RollingBallIsCaughtAndCannotDriveItselfUnderTheNet(float x, float y)
        {
            // Regression: the net used to stop the ball's centre but keep its rolling spin; with spin–slip friction on
            // the grass the spin turned back into forward speed and the ball crept under the pegged bottom edge.
            var v = new Vector3(0f, 0f, -25f);
            float r = new BallParams().Radius;
            var (minZ, pos, vel, _) = ShootIntoNet(new Vector3(x, y, 1.0f), v, 2.5f, RollingSpin(v, r));
            _out.WriteLine($"rolling x={x} y={y}: deepest z = {minZ:F3}, final pos = {pos}, final vel = {vel}");
            Assert.True(minZ > -(PitchGeometry.GoalDepthBottom + r), $"ball went through the net: deepest z = {minZ}");
            // This test is about not passing through the net. A ball that hits the pegged bottom edge may roll a little
            // back out over the line (allowed rebound = 1 − ImpactAbsorption), but never behind the net.
            Assert.True(pos.Z < 0.5f && pos.Z > -(PitchGeometry.GoalDepthBottom + r), $"ball should end in or at the goal: {pos}");
            Assert.True(vel.Length() < 1.5f, $"ball should be stopped: v = {vel}");
        }

        [Fact]
        public void NetContactRemovesTheBallsSpinWithItsNormalSpeed()
        {
            var env = new PhysicsEnvironment();
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            for (int i = 0; i < 240; i++) net.Step(Dt, i * Dt);
            var ball = new BallSimulator(new BallParams(), env);
            var v = new Vector3(0f, 0f, -25f);
            ball.Place(new Vector3(0f, 1.2f, 1f));
            ball.Kick(v, RollingSpin(v, ball.Params.Radius));
            using var coupling = new ClothBallCoupling(net, ball);
            float absorption = net.Settings.ImpactAbsorption;
            for (int i = 0; i < 120; i++)
            {
                ball.Step(Dt, i * Dt);
                float spinBefore = ball.State.AngularVelocity.Length();
                net.Step(Dt, i * Dt);
                if (coupling.LastImpulse.Length() > 1e-6f)
                {
                    float spinAfter = ball.State.AngularVelocity.Length();
                    Assert.True(spinAfter <= spinBefore * (1f - absorption) + 1e-3f,
                                $"spin should drop with the impulse: {spinBefore} → {spinAfter}");
                    return;
                }
            }
            Assert.True(false, "ball never touched the net");
        }

        [Fact]
        public void AngledShotIntoTheSideNetIsCaught()
        {
            var (minZ, pos, vel, _) = ShootIntoNet(new Vector3(1.5f, 1.0f, 1.0f), new Vector3(18f, 1f, -12f));
            _out.WriteLine($"side shot: deepest z = {minZ:F3}, final pos = {pos}, final vel = {vel}");
            Assert.True(pos.X < PitchGeometry.GoalWidth / 2f + 0.5f, $"ball went through the side netting: {pos}");
            Assert.True(pos.Z < 0f, $"ball should stay in the goal: {pos}");
            Assert.True(minZ > -PitchGeometry.GoalDepthBottom - 0.11f);
            Assert.True(vel.Length() < 1.5f, $"ball should be stopped: v = {vel}");
        }

        [Fact]
        public void SlackContactBarelySlowsTheBallButTautNetStopsIt()
        {
            // Momentum conservation: the impulse grows as the net is stretched against its pins.
            var env = new PhysicsEnvironment();
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            for (int i = 0; i < 240; i++) net.Step(Dt, i * Dt);
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(0f, 1.2f, 1f));
            ball.Kick(new Vector3(0, 0, -25f), Vector3.Zero);
            using var coupling = new ClothBallCoupling(net, ball);
            float firstImpulse = -1f, peak = 0f;
            for (int i = 0; i < 200; i++)
            {
                ball.Step(Dt, i * Dt);
                net.Step(Dt, i * Dt);
                if (coupling.InContact && firstImpulse < 0f) firstImpulse = coupling.LastImpulse.Length();
                peak = MathF.Max(peak, coupling.LastImpulse.Length());
            }
            Assert.True(firstImpulse >= 0f, "ball never touched the net");
            Assert.True(peak > firstImpulse * 2f, $"impulse should build up: first {firstImpulse}, peak {peak}");
        }

        [Fact]
        public void DisposingTheCouplingRemovesTheBallCollider()
        {
            var env = new PhysicsEnvironment();
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec { CellSize = 0.5f }, null, env);
            var ball = new BallSimulator(new BallParams(), env);
            var coupling = new ClothBallCoupling(net, ball);
            Assert.Contains(ball.Shape, net.Colliders);
            coupling.Dispose();
            Assert.DoesNotContain(ball.Shape, net.Colliders);
        }

        [Fact]
        public void FlagAndNetFitThePerformanceBudget()
        {
            var env = new PhysicsEnvironment(new Wind.NoiseWindField(new Wind.WindSettings { Speed = 10f, Turbulence = 0.6f }));
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            var flag = ClothLayouts.CreateCornerFlag("flag", PitchGeometry.CornerPositiveX, 1.5f, 0.02f, 0.5f, 0.4f, 12, 10,
                                                     new Vector3(-1, 0, 1), ClothPresets.NylonFlag(), env);
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(0, 1, 1));
            ball.Kick(new Vector3(0, 0, -20f), Vector3.Zero);
            using var coupling = new ClothBallCoupling(net, ball);
            for (int i = 0; i < 120; i++) { net.Step(Dt, i * Dt); flag.Step(Dt, i * Dt); } // warm up JIT

            const int steps = 600;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < steps; i++)
            {
                float t = 1f + i * Dt;
                ball.Step(Dt, t);
                net.Step(Dt, t);
                flag.Step(Dt, t);
            }
            sw.Stop();
            double perStepMs = sw.Elapsed.TotalMilliseconds / steps;
            _out.WriteLine($"net {net.ParticleCount} particles / {net.Springs.Count} springs, flag {flag.ParticleCount} particles: " +
                           $"{perStepMs:F3} ms per 120 Hz step");
            // Generous bound for CI machines; the real budget (2 ms per frame) is checked in the Unity profiler.
            Assert.True(perStepMs < 10.0, $"cloth step too slow: {perStepMs} ms");
        }
    }
}
