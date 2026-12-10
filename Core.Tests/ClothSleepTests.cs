using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>G1b: cloth sleeping, per-frame normals and the cheaper per-step work must not change the motion.</summary>
    public class ClothSleepTests
    {
        const float Dt = 1f / 120f;
        readonly ITestOutputHelper _out;

        public ClothSleepTests(ITestOutputHelper output) { _out = output; }

        static ClothSystem Net(PhysicsEnvironment env, bool sleep)
        {
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), env);
            net.AllowSleep = sleep;
            return net;
        }

        static ClothSystem Flag(PhysicsEnvironment env)
        {
            var flag = ClothLayouts.CreateCornerFlag("flag", PitchGeometry.CornerPositiveX, 1.5f, 0.02f, 0.5f, 0.4f, 12, 10,
                                                     new Vector3(-1, 0, 1), ClothPresets.NylonFlag(), env);
            flag.AllowSleep = true;
            return flag;
        }

        static float MaxDistance(Vector3[] a, Vector3[] b)
        {
            float m = 0f;
            for (int k = 0; k < a.Length; k++) m = MathF.Max(m, Vector3.Distance(a[k], b[k]));
            return m;
        }

        /// <summary>
        /// The net + ball impact is chaotic: two never-slept nets that differ by 0.01 mm before a shot end up ~0.2 m apart
        /// 2 s later (measured while writing this test). So the exact check is: once woken, the slept net moves exactly
        /// like an awake net that starts from the same state (the reference is loaded through <c>ReadState</c> while the
        /// sleeper sleeps and is stepped normally from the step it wakes). Against a never-slept net the shapes before
        /// the shot must agree to a few millimetres and the shot must end the same way (ball caught in the goal).
        /// </summary>
        [Fact]
        public void SleepingNetWakesBeforeTheBallAndThenReactsExactlyLikeAnAwakeNet()
        {
            var env = new PhysicsEnvironment();
            var sleeper = Net(env, true);
            var neverSlept = Net(env, false);
            var reference = Net(env, false);
            // A penalty: the ball waits on the spot while the nets settle.
            var ballA = new BallSimulator(new BallParams(), env);
            var ballN = new BallSimulator(new BallParams(), env);
            var ballR = new BallSimulator(new BallParams(), env);
            Vector3 spot = new Vector3(0.4f, 0.11f, PitchGeometry.PenaltySpotDistance);
            ballA.Place(spot); ballN.Place(spot); ballR.Place(spot);
            using var ca = new ClothBallCoupling(sleeper, ballA);
            using var cn = new ClothBallCoupling(neverSlept, ballN);
            using var cr = new ClothBallCoupling(reference, ballR);

            int step = 0;
            for (; step < 120 * 12; step++)
            {
                float t = step * Dt;
                ballA.Step(Dt, t); ballN.Step(Dt, t); ballR.Step(Dt, t);
                sleeper.Step(Dt, t); neverSlept.Step(Dt, t);
            }
            Assert.True(sleeper.IsSleeping, "the settled net should be asleep while the ball waits on the spot");
            Assert.False(neverSlept.IsSleeping);
            float before = MaxDistance(sleeper.Positions, neverSlept.Positions);
            _out.WriteLine($"before the shot: slept vs never-slept {before * 1000f:F3} mm, slept steps {sleeper.SleptSteps}");
            Assert.True(before < 0.01f, $"the net fell asleep too early: {before * 1000f} mm from the never-slept net");

            // Same shot at every net: 28 m/s with some curl into the right side.
            var v = new Vector3(-0.2f, 2.2f, -28f);
            var w = new Vector3(0f, 12f, 0f);
            ballA.Kick(v, w); ballN.Kick(v, w); ballR.Kick(v, w);
            var state = new float[sleeper.StateSize];
            int wokeAt = -1, firstContact = -1;
            float maxDiff = 0f, maxBallDiff = 0f;
            for (int i = 0; i < 120 * 2; i++, step++)
            {
                float t = step * Dt;
                ballA.Step(Dt, t); ballN.Step(Dt, t); ballR.Step(Dt, t);
                if (sleeper.IsSleeping)
                {
                    sleeper.WriteState(state); // the reference waits in the sleeper's frozen state
                    reference.ReadState(state);
                }
                sleeper.Step(Dt, t); neverSlept.Step(Dt, t);
                if (!sleeper.IsSleeping)
                {
                    if (wokeAt < 0) wokeAt = i;
                    reference.Step(Dt, t);
                    maxDiff = MathF.Max(maxDiff, MaxDistance(sleeper.Positions, reference.Positions));
                    maxBallDiff = MathF.Max(maxBallDiff, Vector3.Distance(ballA.State.Position, ballR.State.Position));
                }
                if (firstContact < 0 && ca.InContact) firstContact = i;
            }
            _out.WriteLine($"woke at step {wokeAt}, first contact at step {firstContact}; slept vs awake reference: " +
                           $"net {maxDiff * 1000f:F4} mm, ball {maxBallDiff * 1000f:F4} mm");
            Assert.True(firstContact > 0, "the shot should hit the net");
            Assert.True(wokeAt >= 0 && wokeAt < firstContact - 5, "the net must wake several steps before the ball touches it");
            Assert.True(maxDiff < 0.001f, $"woken net differs from an awake net by {maxDiff * 1000f} mm");
            Assert.True(maxBallDiff < 0.001f, $"ball differs by {maxBallDiff * 1000f} mm");

            // Never-slept comparison: the same outcome (caught inside the goal, stopped).
            float r = new BallParams().Radius;
            foreach (var b in new[] { ballA, ballN })
            {
                var p = b.State.Position;
                Assert.True(p.Z < 0f && p.Z > -(PitchGeometry.GoalDepthBottom + r), $"ball should rest inside the goal: {p}");
                Assert.True(b.State.Velocity.Length() < 1.5f, $"ball should be stopped: {b.State.Velocity}");
            }
        }

        [Fact]
        public void SleepingNetStaysAsleepWithNoBallNearby()
        {
            var env = new PhysicsEnvironment();
            var net = Net(env, true);
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(-10f, 0.11f, 25f));
            using var coupling = new ClothBallCoupling(net, ball);
            int step = 0;
            for (; step < 120 * 12; step++) { ball.Step(Dt, step * Dt); net.Step(Dt, step * Dt); }
            Assert.True(net.IsSleeping);

            // The ball rolls across the pitch far from the goal: the net keeps sleeping and does not move.
            var snapshot = (Vector3[])net.Positions.Clone();
            int version = net.StateVersion;
            long slept = net.SleptSteps;
            ball.Kick(new Vector3(8f, 0f, 0f), Vector3.Zero);
            for (int i = 0; i < 120 * 3; i++, step++) { ball.Step(Dt, step * Dt); net.Step(Dt, step * Dt); }
            Assert.True(net.IsSleeping);
            Assert.Equal(version, net.StateVersion);
            Assert.Equal(slept + 360, net.SleptSteps);
            Assert.Equal(0f, MaxDistance(snapshot, net.Positions));
            Assert.False(coupling.InContact);
        }

        [Fact]
        public void NetDoesNotSleepWhileTheBallMovesInsideIt()
        {
            var env = new PhysicsEnvironment();
            var net = Net(env, true);
            for (int i = 0; i < 120 * 12; i++) net.Step(Dt, i * Dt);
            Assert.True(net.IsSleeping);
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(0f, 0.11f, -1f));
            ball.Kick(new Vector3(0.5f, 0f, 0f), Vector3.Zero);
            using var coupling = new ClothBallCoupling(net, ball);
            ball.Step(Dt, 12f);
            net.Step(Dt, 12f);
            Assert.False(net.IsSleeping); // a collider was added inside the bounds and moves
        }

        [Fact]
        public void FlagInLightWindDoesNotSleepWithTheCornerFlagSettings()
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 1.5f, Turbulence = 0.5f }));
            var flag = Flag(env);
            flag.SleepSpeedThreshold = 0.08f;
            flag.SleepMaxWindSpeed = 0.75f;
            for (int i = 0; i < 120 * 15; i++) flag.Step(Dt, i * Dt);
            Assert.Equal(0, flag.SleptSteps);
            Assert.False(flag.IsSleeping);
        }

        [Fact]
        public void FlagInWindNeverSleeps()
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 4f, Turbulence = 0.5f }));
            var flag = Flag(env);
            bool slept = false;
            flag.SleepChanged += asleep => slept |= asleep;
            for (int i = 0; i < 120 * 15; i++) flag.Step(Dt, i * Dt);
            Assert.False(slept);
            Assert.Equal(0, flag.SleptSteps);
        }

        [Fact]
        public void FlagSleepsInCalmAirAndWakesWhenTheWindRises()
        {
            var settings = new WindSettings { Speed = 0f, Turbulence = 0.5f };
            var env = new PhysicsEnvironment(new NoiseWindField(settings));
            var flag = Flag(env);
            // As configured by CornerFlagCloth: a light flag keeps twitching a few cm/s, so it sleeps below 8 cm/s,
            // but only in calm air.
            flag.SleepSpeedThreshold = 0.08f;
            flag.SleepMaxWindSpeed = 0.75f;
            int step = 0;
            for (; step < 120 * 20 && !flag.IsSleeping; step++) flag.Step(Dt, step * Dt);
            Assert.True(flag.IsSleeping, "a flag in calm air should come to rest and sleep");

            // The wind picks up.
            env.Wind = new NoiseWindField(new WindSettings { Speed = 3f, Turbulence = 0.5f });
            flag.Step(Dt, step * Dt);
            Assert.False(flag.IsSleeping);
        }

        [Fact]
        public void MovingAPinWakesTheCloth()
        {
            var env = new PhysicsEnvironment();
            var flag = Flag(env);
            flag.Sleep();
            Assert.True(flag.IsSleeping);
            flag.Step(Dt, 0f);
            Assert.True(flag.IsSleeping);
            int pin = flag.Index(0, 0);
            flag.SetPinTarget(pin, flag.PinTargets[pin] + new Vector3(0f, 0.01f, 0f));
            flag.Step(Dt, Dt);
            Assert.False(flag.IsSleeping);
        }

        [Fact]
        public void KeepAwakeConditionAndExplicitWake()
        {
            var flag = Flag(new PhysicsEnvironment());
            bool keep = false;
            flag.KeepAwakeConditions.Add(() => keep);
            flag.Sleep();
            flag.Step(Dt, 0f);
            Assert.True(flag.IsSleeping);
            keep = true;
            flag.Step(Dt, Dt);
            Assert.False(flag.IsSleeping);
            keep = false;
            flag.Sleep();
            flag.Wake();
            Assert.False(flag.IsSleeping);
            flag.Sleep();
            flag.ResetToRest();
            Assert.False(flag.IsSleeping);
        }

        [Fact]
        public void DisallowingSleepWakesAndSleepIsOffByDefault()
        {
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), new PhysicsEnvironment());
            Assert.False(net.AllowSleep);
            for (int i = 0; i < 120 * 12; i++) net.Step(Dt, i * Dt);
            Assert.False(net.IsSleeping);
            net.AllowSleep = true;
            net.Sleep();
            net.AllowSleep = false;
            Assert.False(net.IsSleeping);
        }

        [Fact]
        public void FallingAsleepZeroesTheVelocities()
        {
            var env = new PhysicsEnvironment();
            var net = Net(env, true);
            for (int i = 0; i < 60; i++) net.Step(Dt, i * Dt);
            Assert.True(net.TotalKineticEnergy(Dt) > 0f);
            net.Sleep();
            Assert.Equal(0f, net.TotalKineticEnergy(Dt));
        }

        [Fact]
        public void NormalsComputedOncePerFrameMatchNormalsComputedEveryStep()
        {
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 6f, Turbulence = 0.6f }));
            var a = Flag(env); a.AllowSleep = false;
            var b = Flag(env); b.AllowSleep = false;
            b.RecomputeNormalsEachStep = false;
            for (int frame = 0; frame < 120; frame++)
            {
                int version = b.StateVersion;
                for (int s = 0; s < 2; s++) // two steps per rendered frame
                {
                    float t = (frame * 2 + s) * Dt;
                    a.Step(Dt, t); b.Step(Dt, t);
                }
                Assert.Equal(version + 2, b.StateVersion);
                Assert.True(b.NormalsDirty);
                Assert.True(b.EnsureNormals());
                Assert.False(b.EnsureNormals()); // second request in the same frame is free
                Assert.Equal(0f, MaxDistance(a.Positions, b.Positions)); // normals never feed back into the motion
                for (int k = 0; k < a.ParticleCount; k++)
                {
                    Assert.True(Vector3.Distance(a.Normals[k], b.Normals[k]) < 1e-6f, $"normal {k}");
                    Assert.Equal(1f, b.Normals[k].Length(), 4);
                }
            }
        }

        [Fact]
        public void FarBallIsCulledWithoutChangingTheMotion()
        {
            // A ball far from the net is culled by the bounds test; the net must move exactly as with no ball at all.
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 5f, Turbulence = 0.6f }));
            var withBall = Net(env, false);
            var without = Net(env, false);
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(5f, 0.11f, 15f));
            ball.Kick(new Vector3(0f, 0f, 6f), Vector3.Zero);
            using var coupling = new ClothBallCoupling(withBall, ball);
            for (int i = 0; i < 600; i++)
            {
                float t = i * Dt;
                ball.Step(Dt, t);
                withBall.Step(Dt, t);
                without.Step(Dt, t);
            }
            Assert.Equal(0f, MaxDistance(withBall.Positions, without.Positions));
        }

        [Fact]
        public void BoundsContainEveryParticle()
        {
            var net = Net(new PhysicsEnvironment(), false);
            for (int i = 0; i < 30; i++) net.Step(Dt, i * Dt);
            // Bounds are taken after integration; constraints move particles by millimetres at most here.
            foreach (var p in net.Positions)
            {
                Assert.True(p.X >= net.BoundsMin.X - 0.01f && p.X <= net.BoundsMax.X + 0.01f);
                Assert.True(p.Y >= net.BoundsMin.Y - 0.01f && p.Y <= net.BoundsMax.Y + 0.01f);
                Assert.True(p.Z >= net.BoundsMin.Z - 0.01f && p.Z <= net.BoundsMax.Z + 0.01f);
            }
        }
    }
}
