using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Player;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    public class C1KickPlanningTests
    {
        static void Near(Vector3 expected, Vector3 actual, float tolerance)
        {
            float d = Vector3.Distance(expected, actual);
            Assert.True(d <= tolerance, $"expected {expected}, got {actual} (off by {d:F4} m)");
        }

        [Fact]
        public void YawHelpersAgreeWithUnityConvention()
        {
            Near(Vector3.UnitZ, Yaw.Forward(0f), 1e-6f);
            Near(Vector3.UnitX, Yaw.Right(0f), 1e-6f);
            Near(Vector3.UnitX, Yaw.Forward(MathF.PI / 2f), 1e-6f);        // +90° faces +X
            for (float y = -3f; y < 3f; y += 0.37f)
            {
                Near(Yaw.Forward(y), Yaw.Rotate(y, Vector3.UnitZ), 1e-5f);
                Near(Yaw.Right(y), Yaw.Rotate(y, Vector3.UnitX), 1e-5f);
                Near(Yaw.Right(y), Yaw.RightOf(Yaw.Forward(y)), 1e-5f);
                Assert.Equal(Yaw.Wrap(y), Yaw.Of(Yaw.Forward(y)), 4);
                var v = new Vector3(0.3f, 0.5f, -1.2f);
                Near(v, Yaw.InverseRotate(y, Yaw.Rotate(y, v)), 1e-5f);
            }
        }

        [Fact]
        public void ApproachAngleWidensForInsideCurlAndNarrowsForOutside()
        {
            var s = new KickApproachSettings();
            float straight = KickApproachPlanner.ApproachAngle(0f, 1f, s);
            Assert.Equal(s.BaseAngleDegrees, straight, 4);
            // Right foot, inside of the foot: ball bends to the kicker's left = negative side spin.
            float inside = KickApproachPlanner.ApproachAngle(-30f, 1f, s);
            float outside = KickApproachPlanner.ApproachAngle(30f, 1f, s);
            Assert.True(inside > straight && outside < straight, $"inside {inside}, straight {straight}, outside {outside}");
            // Mirrored for a left foot.
            Assert.Equal(inside, KickApproachPlanner.ApproachAngle(30f, -1f, s), 4);
            // Clamped.
            Assert.Equal(s.MaxAngleDegrees, KickApproachPlanner.ApproachAngle(-1000f, 1f, new KickApproachSettings { CurveGainDegrees = 60f }), 4);
            Assert.Equal(s.MinAngleDegrees, KickApproachPlanner.ApproachAngle(1000f, 1f, new KickApproachSettings { CurveGainDegrees = 60f }), 4);
        }

        public static IEnumerable<object[]> Cases()
        {
            var profiles = new[] { KickClipProfile.Penalty(), KickClipProfile.InstepStrike(), KickClipProfile.SidePass() };
            var kicks = new[]
            {
                (PitchGeometry.PenaltySpot + new Vector3(0, 0.11f, 0), PitchGeometry.GoalMouthPoint(0.9f, 0.8f), 0f),
                (new Vector3(-8f, 0.11f, 21f), PitchGeometry.GoalMouthPoint(0.1f, 0.7f), -35f),    // free kick, curler
                (new Vector3(12f, 0.11f, 24f), PitchGeometry.GoalMouthPoint(0.5f, 0.5f), 20f),
                (new Vector3(33.5f, 0.11f, 0.5f), new Vector3(0f, 1.8f, 6f), -25f),                 // corner cross
            };
            foreach (var p in profiles)
                foreach (var k in kicks)
                    yield return new object[] { p, k.Item1, k.Item2, k.Item3 };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void PlanPutsTheKickingFootOnTheBall(KickClipProfile profile, Vector3 ball, Vector3 target, float spin)
        {
            var s = new KickApproachSettings();
            var plan = KickApproachPlanner.Plan(ball, target, spin, profile, s);

            // The clip's instep at contact (plus the ball offset along its run) lands on the ball centre.
            Vector3 clipBall = Yaw.Flat(profile.ContactPoint) + profile.RunDirection * s.BallOffset;
            Near(Yaw.Flat(ball), plan.ClipToWorld(clipBall), 1e-4f);

            // The clip's run direction lines up with the run heading, which makes the requested angle with the shot.
            Near(plan.RunHeading, Yaw.Rotate(plan.KickStartYaw, profile.RunDirection), 1e-4f);
            float angle = MathF.Acos(System.Math.Clamp(Vector3.Dot(plan.RunHeading, plan.ShotDirection), -1f, 1f)) * 180f / MathF.PI;
            Assert.Equal(plan.ApproachAngleDegrees, angle, 2);

            // A right-footer comes from the left of the shot line.
            Vector3 right = Yaw.RightOf(plan.ShotDirection);
            Assert.True(Vector3.Dot(plan.ApproachStart - Yaw.Flat(ball), right) < 0f, "run-up should start on the left");

            // The path ends at the kick start with the run heading, and starts at the approach start.
            Near(plan.KickStartPosition, plan.Path.PointAt(plan.Path.Length), 1e-3f);
            Near(plan.RunHeading, plan.Path.TangentAt(plan.Path.Length), 2e-2f);
            Near(plan.ApproachStart, plan.Path.PointAt(0f), 1e-3f);
            Assert.InRange(plan.Path.Length, s.RunUpDistance * 0.99f, s.RunUpDistance * 1.1f);

            // Supporting foot ~25 cm to the left of the ball, slightly behind it.
            Vector3 plant = plan.PlantPoint - Yaw.Flat(ball);
            Assert.Equal(-s.PlantSideOffset, Vector3.Dot(plant, right), 3);
            Assert.Equal(-s.PlantBackOffset, Vector3.Dot(plant, plan.ShotDirection), 3);
            Assert.Equal(0f, plan.PlantPoint.Y, 5);
        }

        [Fact]
        public void PlanFromAGivenStartBeginsThere()
        {
            var profile = KickClipProfile.InstepStrike();
            Vector3 ball = new Vector3(5f, 0.11f, 22f);
            Vector3 start = new Vector3(1f, 0f, 27f);
            var plan = KickApproachPlanner.Plan(ball, PitchGeometry.GoalMouthPoint(0.2f, 0.6f), -20f, profile,
                                                new KickApproachSettings(), start, ball - start);
            Near(start, plan.Path.PointAt(0f), 1e-3f);
            Near(plan.KickStartPosition, plan.Path.End, 1e-4f);
        }

        [Fact]
        public void PathIsParameterisedByArcLength()
        {
            var path = new ApproachPath(new Vector3(0, 0, 0), new Vector3(0, 0, 2), new Vector3(2, 0, 3), new Vector3(4, 0, 3));
            Assert.True(path.Length > Vector3.Distance(path.Start, path.End));
            int n = 40;
            float step = path.Length / n;
            for (int i = 0; i < n; i++)
            {
                float d = Vector3.Distance(path.PointAt(i * step), path.PointAt((i + 1) * step));
                Assert.InRange(d, step * 0.97f, step * 1.001f);
            }
            Near(Vector3.UnitZ, path.TangentAt(0f), 1e-3f);
            Near(Vector3.UnitX, path.TangentAt(path.Length), 1e-3f);
            Near(path.End, path.PointAt(path.Length + 5f), 1e-6f);
            var samples = new List<Vector3>();
            path.Sample(samples, 10);
            Assert.Equal(10, samples.Count);
        }

        [Fact]
        public void TimingWeights()
        {
            Assert.Equal(1f, KickTiming.Bell(0.5f, 0.5f, 0.1f), 5);
            Assert.Equal(0.5f, KickTiming.Bell(0.55f, 0.5f, 0.1f), 4);
            Assert.Equal(0f, KickTiming.Bell(0.61f, 0.5f, 0.1f), 5);
            Assert.Equal(0f, KickTiming.Window(0f, 0.1f, 0.2f, 0.3f, 0.4f), 5);
            Assert.Equal(1f, KickTiming.Window(0.25f, 0.1f, 0.2f, 0.3f, 0.4f), 5);
            Assert.InRange(KickTiming.Window(0.15f, 0.1f, 0.2f, 0.3f, 0.4f), 0.01f, 0.99f);
            var p = KickClipProfile.Penalty();
            Assert.Equal(p.Duration * p.ContactTime, KickTiming.ClipToContact(p), 5);
            Assert.Equal(p.Duration * p.ContactTime / 2f, KickTiming.ClipToContact(p, 2f), 5);
            Assert.Equal(2f + p.ContactSeconds, KickTiming.StartToContact(5f, 2.5f, p), 4);
        }

        [Fact]
        public void ContactDetectorFindsTheLowFastStrike()
        {
            var times = new List<float>();
            var foot = new List<Vector3>();
            const float duration = 1.2f;
            for (int i = 0; i <= 72; i++)
            {
                float t = i / 60f;
                times.Add(t);
                // Strike: a fast low swing through t = 0.5. Wind-up: an even faster move at t = 0.15, but high (ignored).
                float z = 1.5f * MathF.Tanh((t - 0.5f) / 0.06f) + 3f * MathF.Tanh((t - 0.15f) / 0.03f);
                float y = 0.1f + 2f * (t - 0.5f) * (t - 0.5f) + (t < 0.3f ? 0.5f : 0f);
                foot.Add(new Vector3(0f, y, z));
            }
            float n = FootContactDetector.Detect(times, foot, duration, 0.2f, -1f);
            Assert.InRange(n * duration, 0.45f, 0.56f);
            Assert.Equal(0.33f, FootContactDetector.Detect(times, foot, duration, -1f, 0.33f), 5); // nothing low enough
            Assert.Equal(0.4f, FootContactDetector.Detect(null, foot, duration, 0.2f, 0.4f), 5);
        }

        [Fact]
        public void CalibrationBlendsAndRejectsOutliers()
        {
            var p = KickClipProfile.InstepStrike();
            var original = p.ContactPoint;
            var measured = original + new Vector3(0.1f, 0f, -0.2f);
            Assert.True(p.Calibrate(measured, 0.5f));
            Near(original + new Vector3(0.05f, 0f, -0.1f), p.ContactPoint, 1e-5f);
            Assert.False(p.Calibrate(new Vector3(10f, 0f, 0f), 1f));
            Assert.False(p.Calibrate(new Vector3(float.NaN, 0f, 0f), 1f));
            var c = p.Clone();
            c.ContactTime = 0.9f;
            Assert.NotEqual(c.ContactTime, p.ContactTime);
        }

        [Fact]
        public void DefaultProfilesRunTowardTheBall()
        {
            foreach (var p in new[] { KickClipProfile.Penalty(), KickClipProfile.InstepStrike(), KickClipProfile.SidePass() })
            {
                Assert.InRange(p.ContactTime, 0.1f, 0.9f);
                Assert.True(p.RunDirection.Z > 0.9f, $"{p.Name}: {p.RunDirection}");
                Assert.Equal(1f, p.RunDirection.Length(), 4);
                // Supporting foot beside the ball, on the left of a right-footed kick (20–35 cm from the instep).
                float side = p.ContactPoint.X - p.PlantFoot.X;
                Assert.InRange(side, 0.05f, 0.35f);
            }
        }
    }

    public class C1FootIkTests
    {
        [Fact]
        public void ReachesTargetKeepsLengthsAndBendsTowardHint()
        {
            Vector3 hip = new Vector3(0.1f, 0.95f, 0f), knee = new Vector3(0.1f, 0.5f, 0.05f), ankle = new Vector3(0.1f, 0.08f, 0f);
            float l1 = Vector3.Distance(hip, knee), l2 = Vector3.Distance(knee, ankle);
            var rnd = new Random(7);
            for (int i = 0; i < 200; i++)
            {
                Vector3 target = hip + new Vector3((float)rnd.NextDouble() - 0.5f, -0.3f - 0.5f * (float)rnd.NextDouble(),
                                                   (float)rnd.NextDouble() - 0.5f) * 1.1f;
                Vector3 hint = knee + new Vector3(0f, 0f, 1f);
                bool reached = TwoBoneIkSolver.Solve(hip, knee, ankle, target, hint, out var k, out var a);
                Assert.Equal(l1, Vector3.Distance(hip, k), 3);
                Assert.Equal(l2, Vector3.Distance(k, a), 3);
                float d = Vector3.Distance(hip, target);
                if (d < l1 + l2 - 1e-3f && d > MathF.Abs(l1 - l2) + 1e-3f)
                {
                    Assert.True(reached);
                    Assert.True(Vector3.Distance(a, target) < 1e-3f);
                    // The knee is on the hint's side of the hip–ankle line.
                    Vector3 dir = Vector3.Normalize(target - hip);
                    Vector3 kneeOff = (k - hip) - dir * Vector3.Dot(k - hip, dir);
                    Vector3 hintOff = (hint - hip) - dir * Vector3.Dot(hint - hip, dir);
                    if (hintOff.Length() > 0.05f) Assert.True(Vector3.Dot(kneeOff, hintOff) > -1e-4f);
                }
                else
                {
                    // Out of reach: the leg points at the target.
                    Vector3 dir = Vector3.Normalize(target - hip);
                    Assert.True(Vector3.Dot(Vector3.Normalize(a - hip), dir) > 0.999f);
                }
            }
        }

        [Fact]
        public void TargetAtCurrentAnkleChangesNothing()
        {
            Vector3 hip = new Vector3(0, 1, 0), knee = new Vector3(0, 0.55f, 0.08f), ankle = new Vector3(0, 0.1f, 0);
            TwoBoneIkSolver.Solve(hip, knee, ankle, ankle, knee + Vector3.UnitZ, out var k, out var a);
            Assert.True(Vector3.Distance(a, ankle) < 1e-4f);
            Assert.True(Vector3.Distance(k, knee) < 1e-3f);
        }
    }

    public class C1ShirtTests
    {
        /// <summary>Synthetic T-pose body: torso cylinder (r = 0.15 m) from 0.85 to 1.5 m, neck, two arms along ±X.</summary>
        internal static (List<ShirtBodyPoint> body, ShirtSkeleton skeleton) CylinderBody()
        {
            var body = new List<ShirtBodyPoint>();
            for (float y = 0.85f; y <= 1.46f; y += 0.01f)
                for (int i = 0; i < 72; i++)
                {
                    float a = i * MathF.PI * 2f / 72f;
                    body.Add(new ShirtBodyPoint(new Vector3(0.15f * MathF.Cos(a), y, 0.11f * MathF.Sin(a)), ShirtBodyPart.Torso));
                }
            for (float y = 1.46f; y <= 1.58f; y += 0.01f)
                for (int i = 0; i < 36; i++)
                {
                    float a = i * MathF.PI * 2f / 36f;
                    body.Add(new ShirtBodyPoint(new Vector3(0.06f * MathF.Cos(a), y, 0.06f * MathF.Sin(a)), ShirtBodyPart.Torso));
                }
            foreach (float side in new[] { -1f, 1f })
                for (float x = 0.15f; x <= 0.45f; x += 0.01f)
                    for (int i = 0; i < 24; i++)
                    {
                        float a = i * MathF.PI * 2f / 24f;
                        body.Add(new ShirtBodyPoint(new Vector3(side * x, 1.42f + 0.05f * MathF.Cos(a), 0.05f * MathF.Sin(a)),
                                                    side < 0 ? ShirtBodyPart.LeftArm : ShirtBodyPart.RightArm));
                    }
            var sk = new ShirtSkeleton
            {
                Hips = new Vector3(0, 1.0f, 0), Neck = new Vector3(0, 1.5f, 0),
                LeftShoulder = new Vector3(-0.15f, 1.42f, 0), LeftElbow = new Vector3(-0.43f, 1.42f, 0),
                RightShoulder = new Vector3(0.15f, 1.42f, 0), RightElbow = new Vector3(0.43f, 1.42f, 0),
            };
            return (body, sk);
        }

        [Fact]
        public void ShirtFitsOutsideTheBodyWithOutwardTriangles()
        {
            var (body, sk) = CylinderBody();
            var s = new ShirtFitSettings();
            var shirt = ShirtMeshBuilder.Build(body, sk, s);
            int torsoVerts = (s.Segments + 1) * s.Rings, sleeveVerts = (s.SleeveSegments + 1) * s.SleeveRings;
            Assert.Equal(torsoVerts + 2 * sleeveVerts, shirt.VertexCount);
            Assert.Equal(torsoVerts, shirt.LeftSleeveStart);
            Assert.Equal(shirt.VertexCount, shirt.Stiffness.Length);
            Assert.Equal(shirt.VertexCount, shirt.UVs.Length);

            // Torso vertices at body heights are outside the elliptic cylinder by about the offset.
            for (int v = 0; v < torsoVerts; v++)
            {
                Vector3 p = shirt.Positions[v];
                if (p.Y < 0.9f || p.Y > 1.4f) continue;
                float e = MathF.Sqrt(p.X * p.X / (0.15f * 0.15f) + p.Z * p.Z / (0.11f * 0.11f)); // 1 on the body
                Assert.True(e > 1.02f, $"vertex {v} at {p} is inside the body (e = {e:F3})");
                Assert.True(e < 1.4f, $"vertex {v} at {p} is far from the body (e = {e:F3})");
            }

            // Sleeve vertices beyond the shoulder sit around the arm (radius 0.05) + offset.
            for (int v = shirt.LeftSleeveStart; v < shirt.VertexCount; v++)
            {
                Vector3 p = shirt.Positions[v];
                if (MathF.Abs(p.X) < 0.2f) continue;
                float r = MathF.Sqrt((p.Y - 1.42f) * (p.Y - 1.42f) + p.Z * p.Z);
                Assert.InRange(r, 0.05f + 0.5f * s.Offset, 0.05f + 3f * s.Offset);
            }

            // Every triangle faces away from its tube's axis.
            for (int t = 0; t < shirt.Triangles.Length; t += 3)
            {
                Vector3 a = shirt.Positions[shirt.Triangles[t]], b = shirt.Positions[shirt.Triangles[t + 1]],
                        c = shirt.Positions[shirt.Triangles[t + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                Vector3 m = (a + b + c) / 3f;
                Vector3 outward = shirt.Parts[shirt.Triangles[t]] == ShirtBodyPart.Torso
                    ? new Vector3(m.X, 0f, m.Z)
                    : new Vector3(0f, m.Y - 1.42f, m.Z);
                if (outward.LengthSquared() < 1e-6f || n.LengthSquared() < 1e-12f) continue;
                Assert.True(Vector3.Dot(n, outward) > 0f, $"triangle {t / 3} faces inward");
            }

            // Stiffness: 0 at the collar, 1 at the hem; sleeves held at the shoulder, free at the cuff.
            Assert.Equal(1f, shirt.Stiffness[0], 4);
            Assert.Equal(0f, shirt.Stiffness[torsoVerts - 1], 4);
            Assert.Equal(0f, shirt.Stiffness[shirt.LeftSleeveStart], 4);
            Assert.Equal(1f, shirt.Stiffness[shirt.RightSleeveStart - 1], 4);
            foreach (var uv in shirt.UVs)
            {
                Assert.InRange(uv.X, 0f, 1f);
                Assert.InRange(uv.Y, 0f, 1f);
            }
        }

        [Fact]
        public void TopologyWeldsTheSeamAndBuildsSprings()
        {
            var (body, sk) = CylinderBody();
            var s = new ShirtFitSettings();
            var shirt = ShirtMeshBuilder.Build(body, sk, s);
            var topo = ShirtClothTopology.Build(shirt.Positions, shirt.Triangles, shirt.UVs);
            int expected = s.Segments * s.Rings + 2 * s.SleeveSegments * s.SleeveRings;
            Assert.Equal(expected, topo.ParticleCount);
            Assert.Equal(shirt.VertexCount, topo.ParticleOfVertex.Length);
            // Seam column maps onto the first column.
            int cols = s.Segments + 1;
            Assert.Equal(topo.ParticleOfVertex[0], topo.ParticleOfVertex[cols - 1]);
            int structural = 0, bend = 0;
            foreach (var sp in topo.Mesh.Springs)
            {
                if (sp.Type == SpringType.Structural) structural++;
                if (sp.Type == SpringType.Bend) bend++;
                Assert.True(sp.RestLength > 0f);
            }
            Assert.True(structural > topo.ParticleCount * 2, $"structural {structural}");
            Assert.True(bend > topo.ParticleCount, $"bend {bend}");
            for (int v = 0; v < shirt.VertexCount; v++)
                Assert.Equal(0f, Vector3.Distance(shirt.Positions[v], topo.Mesh.Positions[topo.ParticleOfVertex[v]]), 4);
        }

        [Fact]
        public void MaxDistanceProjection()
        {
            var pos = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0.03f, 0) };
            var prev = (Vector3[])pos.Clone();
            var targets = new[] { Vector3.Zero, Vector3.Zero, Vector3.Zero };
            var max = new[] { 0.1f, 0.1f, 0.05f };
            int n = ShirtMaxDistance.Project(pos, prev, targets, max, 0f);
            Assert.Equal(1, n);
            Assert.Equal(0.1f, pos[1].Length(), 5);
            Assert.True(Vector3.Distance(pos[1], prev[1]) < 1e-6f); // velocityKeep 0: no velocity added
            Assert.Equal(0.03f, pos[2].Y, 6);         // inside: untouched

            Assert.Equal(0f, ShirtMaxDistance.FromStiffness(0f, 0.05f), 6);
            Assert.Equal(0.05f, ShirtMaxDistance.FromStiffness(1f, 0.05f), 6);
            Assert.True(ShirtMaxDistance.FromStiffness(0.5f, 0.05f) < 0.025f);
        }

        [Fact]
        public void ShirtClothFollowsMovingBodyWithinMaxDistance()
        {
            var (body, sk) = CylinderBody();
            var shirt = ShirtMeshBuilder.Build(body, sk);
            var topo = ShirtClothTopology.Build(shirt.Positions, shirt.Triangles, shirt.UVs);
            var env = new PhysicsEnvironment();
            var cloth = new ClothSystem("shirt", topo.Mesh, ClothPresets.CottonShirt(), env);
            int n = cloth.ParticleCount;
            var maxD = new float[n];
            for (int k = 0; k < n; k++)
            {
                maxD[k] = ShirtMaxDistance.FromStiffness(shirt.Stiffness[topo.VertexOfParticle[k]], 0.05f);
                if (maxD[k] < ShirtMaxDistance.PinThreshold) cloth.Pin(k);
            }
            var torsoCapsule = new CapsuleShape { A = new Vector3(0, 0.9f, 0), B = new Vector3(0, 1.4f, 0), Radius = 0.1f };
            cloth.Colliders.Add(torsoCapsule);

            var targets = new Vector3[n];
            const float dt = 1f / 120f;
            for (int step = 0; step < 240; step++)
            {
                float t = step * dt;
                // The body jogs forward at 3 m/s and sways sideways.
                Vector3 offset = new Vector3(0.1f * MathF.Sin(6f * t), 0f, 3f * t);
                for (int k = 0; k < n; k++)
                {
                    targets[k] = topo.Mesh.Positions[k] + offset;
                    if (cloth.IsPinned(k)) cloth.SetPinTarget(k, targets[k]);
                }
                torsoCapsule.A = new Vector3(0, 0.9f, 0) + offset;
                torsoCapsule.B = new Vector3(0, 1.4f, 0) + offset;
                cloth.Step(dt, t);
                ShirtMaxDistance.Project(cloth.Positions, cloth.PreviousPositions, targets, maxD, 0.5f);
            }
            Assert.Equal(0, cloth.RecoveryCount);
            float maxFree = 0f;
            for (int k = 0; k < n; k++)
            {
                float d = Vector3.Distance(cloth.Positions[k], targets[k]);
                Assert.True(d <= maxD[k] + 1e-4f, $"particle {k} is {d:F3} m from its target (max {maxD[k]:F3})");
                if (!cloth.IsPinned(k)) maxFree = MathF.Max(maxFree, d);
            }
            Assert.True(maxFree > 0.005f, "free particles should move relative to the skinned shape");
        }
    }

    public class C1ReplayStateTests
    {
        static float[] Frame(int state, float time)
        {
            var f = new float[ReplayAnimState.Size];
            ReplayAnimState.Encode(state, time, f);
            return f;
        }

        // What ReplayRecorder.Seek does with Interpolate on: a per-float lerp between two recorded frames.
        static float[] Lerp(float[] a, float[] b, float t)
        {
            var r = new float[a.Length];
            for (int i = 0; i < a.Length; i++) r[i] = a[i] + (b[i] - a[i]) * t;
            return r;
        }

        [Fact]
        public void SameStateBlendKeepsStateAndBlendsTime()
        {
            var blended = Lerp(Frame(3, 0.40f), Frame(3, 0.60f), 0.25f);
            Assert.True(ReplayAnimState.TryDecode(blended, out int state, out float time));
            Assert.Equal(3, state);
            Assert.Equal(0.45f, time, 4);
            // Looping states count loops in the normalized time, so a blend over a loop boundary stays monotonic.
            Assert.True(ReplayAnimState.TryDecode(Lerp(Frame(1, 2.9f), Frame(1, 3.1f), 0.5f), out _, out time));
            Assert.Equal(3.0f, time, 4);
        }

        [Fact]
        public void BlendAcrossAStateChangeIsRejected()
        {
            // Non-integral index.
            Assert.False(ReplayAnimState.TryDecode(Lerp(Frame(1, 0.9f), Frame(3, 0.05f), 0.3f), out _, out _));
            // Integral by coincidence (1 and 3 halfway look like 2): index² gives it away.
            Assert.False(ReplayAnimState.TryDecode(Lerp(Frame(1, 0.9f), Frame(3, 0.05f), 0.5f), out _, out _));
            Assert.False(ReplayAnimState.TryDecode(Lerp(Frame(0, 0.9f), Frame(4, 0.05f), 0.5f), out _, out _));
            // Unknown state (−1) round-trips; the caller ignores it.
            Assert.True(ReplayAnimState.TryDecode(Frame(-1, 0f), out int s, out _));
            Assert.Equal(-1, s);
            // Exact frames decode.
            Assert.True(ReplayAnimState.TryDecode(Lerp(Frame(1, 0.9f), Frame(3, 0.05f), 1f), out s, out float t));
            Assert.Equal(3, s);
            Assert.Equal(0.05f, t, 5);
        }
    }
}
