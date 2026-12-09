using System.Numerics;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Wind;
using Xunit;

namespace Fifini.Core.Tests
{
    public class ClothTests
    {
        static ClothSystem Flag(PhysicsEnvironment env, ClothSettings settings = null)
        {
            // 1 m × 0.6 m flag hanging from a pole along its left edge (i = 0)
            var c = ClothSystem.CreateGrid("flag", 11, 7, new Vector3(0, 1.5f, 0), new Vector3(1, 0, 0),
                                           new Vector3(0, -0.6f, 0), settings ?? ClothPresets.NylonFlag(), env);
            for (int j = 0; j < c.ResolutionY; j++) c.Pin(c.Index(0, j));
            return c;
        }

        static void Run(ClothSystem c, float seconds, float dt = 1f / 120f)
        {
            int n = (int)(seconds / dt);
            for (int i = 0; i < n; i++) c.Step(dt, i * dt);
        }

        [Fact]
        public void TopologyIsComplete()
        {
            var c = Flag(new PhysicsEnvironment());
            Assert.Equal(77, c.ParticleCount);
            Assert.Equal(10 * 6 * 2 * 3, c.Triangles.Length);
            int structural = 10 * 7 + 11 * 6, shear = 2 * 10 * 6, bend = 9 * 7 + 11 * 5;
            Assert.Equal(structural + shear + bend, c.Springs.Count);
        }

        [Fact]
        public void PinnedParticlesStayAndFreeOnesHangBelow()
        {
            var c = Flag(new PhysicsEnvironment());
            Vector3 pin = c.Positions[c.Index(0, 3)];
            Run(c, 4f);
            Assert.Equal(pin, c.Positions[c.Index(0, 3)]);
            Vector3 tip = c.Positions[c.Index(10, 0)];
            Assert.True(tip.Y < 1.35f, $"free edge should sag under gravity, tip = {tip}");
            Assert.True(tip.X < 1.05f && tip.X > -0.05f, $"tip = {tip}");
        }

        [Fact]
        public void SpringsStayNearRestLengthWithoutStretchingMuch()
        {
            var c = Flag(new PhysicsEnvironment());
            Run(c, 4f);
            foreach (var s in c.Springs)
                if (s.Type == SpringType.Structural) Assert.InRange(c.Strain(s), -0.5f, 0.15f);
        }

        [Fact]
        public void SettlesWhenThereIsNoWind()
        {
            var c = Flag(new PhysicsEnvironment());
            Run(c, 6f);
            Assert.True(c.TotalKineticEnergy(1f / 120f) < 1e-3f);
        }

        [Fact]
        public void WindPushesFlagDownwindAndStaysFinite()
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings
            { Speed = 9f, DirectionDegrees = 90f, Turbulence = 0.6f }));
            var c = Flag(env);
            Run(c, 6f);
            foreach (var p in c.Positions) Assert.True(Math.VectorUtil.IsFinite(p));
            Vector3 tip = c.Positions[c.Index(10, 3)];
            Assert.True(tip.X > 0.6f, $"flag should stream downwind, tip.x = {tip.X}");
        }

        [Fact]
        public void BallColliderPushesClothOut()
        {
            var env = new PhysicsEnvironment();
            env.Gravity = Vector3.Zero;
            var net = ClothSystem.CreateGrid("net", 9, 9, new Vector3(-1, 0, 0), new Vector3(2, 0, 0),
                                             new Vector3(0, 2, 0), ClothPresets.GoalNet(), env);
            for (int i = 0; i < 9; i++) { net.Pin(net.Index(i, 0)); net.Pin(net.Index(i, 8)); net.Pin(net.Index(0, i)); net.Pin(net.Index(8, i)); }
            var ball = new SphereShape { Center = new Vector3(0, 1, -0.05f), Radius = 0.11f };
            net.Colliders.Add(ball);
            for (int k = 0; k < 60; k++) { ball.Center.Z += 0.005f; net.Step(1f / 120f, k / 120f); }
            Vector3 mid = net.Positions[net.Index(4, 4)];
            Assert.True(mid.Z > 0.15f, $"net should bulge, z = {mid.Z}");
        }

        [Fact]
        public void ReplayStateRoundTrips()
        {
            var c = Flag(new PhysicsEnvironment());
            Run(c, 0.5f);
            var buf = new float[c.StateSize];
            c.WriteState(buf);
            var snapshot = (Vector3[])c.Positions.Clone();
            Run(c, 0.5f);
            c.ReadState(buf);
            Assert.Equal(snapshot, c.Positions);
        }
    }
}
