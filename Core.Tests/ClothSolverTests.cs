using System;
using System.Numerics;
using Fifini.Core.Cloth;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.Wind;
using Xunit;

namespace Fifini.Core.Tests
{
    public class ClothSolverTests
    {
        const float Dt = 1f / 120f;

        static PhysicsEnvironment Windy(float speed, float directionDegrees = 90f, float turbulence = 0.6f) =>
            new PhysicsEnvironment(new NoiseWindField(new WindSettings
            { Speed = speed, DirectionDegrees = directionDegrees, Turbulence = turbulence }));

        static ClothSystem Flag(PhysicsEnvironment env, ClothSettings s = null) =>
            ClothLayouts.CreateCornerFlag("flag", Vector3.Zero, 1.5f, 0.02f, 0.5f, 0.4f, 12, 10,
                                          new Vector3(0, 0, 1), s ?? ClothPresets.NylonFlag(), env);

        static void Run(ClothSystem c, float seconds)
        {
            int n = (int)(seconds / Dt);
            for (int i = 0; i < n; i++) c.Step(Dt, i * Dt);
        }

        static void AssertSane(ClothSystem c, float maxDistance, string label)
        {
            for (int k = 0; k < c.ParticleCount; k++)
            {
                Assert.True(VectorUtil.IsFinite(c.Positions[k]), $"{label}: particle {k} not finite");
                Assert.True(c.Positions[k].Length() < maxDistance, $"{label}: particle {k} flew to {c.Positions[k]}");
                Assert.True(VectorUtil.IsFinite(c.Normals[k]), $"{label}: normal {k} not finite");
            }
            Assert.Equal(0, c.RecoveryCount);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.25f)]
        [InlineData(0.5f)]
        [InlineData(0.75f)]
        [InlineData(1f)]
        public void FlagStaysFiniteAcrossStiffnessAndWind(float stiffness)
        {
            foreach (float wind in new[] { 0f, 5f, 10f, 15f, 20f, 25f })
            {
                var s = ClothPresets.NylonFlag();
                s.StructuralStiffness = s.ShearStiffness = s.BendStiffness = stiffness;
                var c = Flag(Windy(wind), s);
                Run(c, 3f);
                AssertSane(c, 10f + wind * 3f * 1.5f, $"flag k={stiffness} wind={wind}");
                if (stiffness >= 1f)
                    foreach (var sp in c.Springs)
                        if (sp.Type == SpringType.Structural)
                            Assert.InRange(c.Strain(sp), -0.9f, 0.6f);
            }
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.5f)]
        [InlineData(1f)]
        public void CoarseNetStaysFiniteAcrossStiffnessAndWind(float stiffness)
        {
            foreach (float wind in new[] { 0f, 12f, 25f })
            {
                var s = ClothPresets.GoalNet();
                s.StructuralStiffness = s.ShearStiffness = s.BendStiffness = stiffness;
                var c = ClothLayouts.CreateGoalNet("net", new GoalNetSpec { CellSize = 0.5f }, s, Windy(wind, 0f));
                Run(c, 2f);
                // Stiffness 0 = no springs: free particles simply blow away with the wind (but stay finite).
                AssertSane(c, 10f + wind * 2f * 1.5f, $"net k={stiffness} wind={wind}");
            }
        }

        [Fact]
        public void ExtremeSettingsDoNotExplode()
        {
            var s = ClothPresets.NylonFlag();
            s.Iterations = 1;
            s.Damping = 0f;
            s.Density = 0.001f;           // almost weightless
            s.DragCoefficient = 5f;
            s.LiftCoefficient = 3f;
            var c = Flag(Windy(25f, 45f, 1f), s);
            Run(c, 3f);
            AssertSane(c, 50f, "extreme");
        }

        [Fact]
        public void HighIterationCountsAreStable()
        {
            var s = ClothPresets.NylonFlag();
            s.Iterations = 12;
            s.StructuralStiffness = s.ShearStiffness = s.BendStiffness = 1f;
            var c = Flag(Windy(25f), s);
            Run(c, 3f);
            AssertSane(c, 10f, "12 iterations, stiffness 1");
            foreach (var sp in c.Springs)
                if (sp.Type == SpringType.Structural) Assert.InRange(c.Strain(sp), -0.5f, 0.25f);
        }

        [Theory]
        [InlineData(90f)]   // toward +X
        [InlineData(0f)]    // toward +Z
        [InlineData(225f)]  // toward −X −Z
        public void FlagStreamsDownwind(float directionDegrees)
        {
            var c = Flag(Windy(10f, directionDegrees, 0.3f));
            Run(c, 5f);
            Vector3 dir = VectorUtil.HeadingToDirection(directionDegrees);
            // Average horizontal offset of the free edge from the pole.
            Vector3 sum = Vector3.Zero;
            int last = c.ResolutionX - 1;
            for (int j = 0; j < c.ResolutionY; j++) sum += c.Positions[c.Index(last, j)];
            Vector3 mean = sum / c.ResolutionY;
            Vector3 offset = new Vector3(mean.X, 0f, mean.Z);
            Assert.True(offset.Length() > 0.3f, $"free edge should stream out, offset = {offset}");
            float cos = Vector3.Dot(Vector3.Normalize(offset), dir);
            Assert.True(cos > 0.8f, $"flag should point downwind ({dir}), offset = {offset}, cos = {cos}");
        }

        [Fact]
        public void FlagDoesNotPenetrateThePole()
        {
            // Wind blows toward −Z, opposite to where the flag starts: it must wrap around the pole, not through it.
            var c = Flag(Windy(10f, 180f, 0.3f));
            Run(c, 4f);
            float r = 0.02f + c.Settings.ParticleRadius;
            for (int k = 0; k < c.ParticleCount; k++)
            {
                Vector3 p = c.Positions[k];
                if (p.Y < 0f || p.Y > 1.5f) continue;
                float d = new Vector2(p.X, p.Z).Length();
                Assert.True(d > r * 0.9f, $"particle {k} inside the pole: {p}");
            }
        }

        [Fact]
        public void DensityChangeIsPickedUpWithoutRebuild()
        {
            var c = Flag(new PhysicsEnvironment());
            float m0 = c.TotalMass;
            c.Settings = ClothPresets.WetShirt();
            c.Step(Dt, 0f);
            Assert.True(c.TotalMass > m0 * 5f, $"mass should follow density: {m0} → {c.TotalMass}");
            Assert.All(c.InverseMass, w => Assert.True(float.IsFinite(w)));
        }

        [Fact]
        public void ContactEventsReportMomentumTransfer()
        {
            var env = new PhysicsEnvironment { Gravity = Vector3.Zero };
            var c = ClothSystem.CreateGrid("sheet", 9, 9, new Vector3(-1, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 2, 0),
                                           ClothPresets.GoalNet(), env);
            var sphere = new SphereShape { Center = new Vector3(0, 1, -0.2f), Radius = 0.11f };
            c.Colliders.Add(sphere);
            Vector3 momentum = Vector3.Zero;
            c.Contact += (k, shape, n, speed) =>
            {
                Assert.Same(sphere, shape);
                Assert.True(speed >= 0f);
                Assert.InRange(n.Length(), 0.99f, 1.01f);
                momentum += n * (c.ParticleMass(k) * speed);
            };
            for (int i = 0; i < 20; i++)
            {
                sphere.Velocity = new Vector3(0, 0, 0.02f / Dt);
                sphere.Center.Z += 0.02f;
                c.Step(Dt, i * Dt);
            }
            Assert.True(momentum.Z > 0f, $"sphere pushes the sheet toward +Z, momentum = {momentum}");
        }

        [Fact]
        public void FaceCollisionsStopASphereFromSlippingBetweenParticles()
        {
            // A coarse sheet (cell 0.5 m) and a small sphere aimed at the centre of a cell: particle-only collision
            // misses it entirely, face collision catches it.
            var env = new PhysicsEnvironment { Gravity = Vector3.Zero };
            Vector3 Bulge(bool faces)
            {
                var c = ClothSystem.CreateGrid("sheet", 5, 5, new Vector3(-1, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 2, 0),
                                               ClothPresets.GoalNet(), env);
                c.FaceCollisions = faces;
                for (int i = 0; i < 5; i++) { c.Pin(c.Index(i, 0)); c.Pin(c.Index(i, 4)); c.Pin(c.Index(0, i)); c.Pin(c.Index(4, i)); }
                var ball = new SphereShape { Center = new Vector3(0.25f, 1.25f, -0.3f), Radius = 0.11f };
                c.Colliders.Add(ball);
                for (int k = 0; k < 40; k++)
                {
                    ball.Velocity = new Vector3(0, 0, 0.02f / Dt);
                    ball.Center.Z += 0.02f;
                    c.Step(Dt, k * Dt);
                }
                return c.Positions[c.Index(2, 2)];
            }
            Assert.True(Bulge(false).Z < 0.05f, "particle-only collision lets the sphere through the hole");
            Assert.True(Bulge(true).Z > 0.15f, "face collision catches the sphere");
        }

        [Fact]
        public void ResetRestoresRestPose()
        {
            var c = Flag(Windy(12f));
            Run(c, 1f);
            c.ResetToRest();
            for (int k = 0; k < c.ParticleCount; k++) Assert.Equal(c.RestPositions[k], c.Positions[k]);
        }

        [Fact]
        public void SameInputsGiveSameOutput()
        {
            var a = Flag(Windy(9f));
            var b = Flag(Windy(9f));
            Run(a, 2f);
            Run(b, 2f);
            Assert.Equal(a.Positions, b.Positions);
        }

        [Fact]
        public void RigidTransformMovesClothPinsAndColliders()
        {
            var c = Flag(new PhysicsEnvironment());
            var before = (Vector3[])c.Positions.Clone();
            var m = Matrix4x4.CreateRotationY(MathF.PI / 2f) * Matrix4x4.CreateTranslation(34f, 0f, 0f);
            c.ApplyRigidTransform(m);
            for (int k = 0; k < c.ParticleCount; k++)
            {
                Vector3 expected = Vector3.Transform(before[k], m);
                Assert.True(Vector3.Distance(expected, c.Positions[k]) < 1e-4f);
                Assert.True(Vector3.Distance(expected, c.RestPositions[k]) < 1e-4f);
            }
            var pole = Assert.IsType<CapsuleShape>(c.Colliders[0]);
            Assert.True(Vector3.Distance(pole.A, new Vector3(34f, 0f, 0f)) < 1e-4f);
            foreach (var sp in c.Springs) Assert.InRange(c.Strain(sp), -1e-4f, 1e-4f);
            Run(c, 1f);
            Assert.Equal(0, c.RecoveryCount);
        }
    }
}
