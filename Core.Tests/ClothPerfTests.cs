using System;
using System.Diagnostics;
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
    /// <summary>
    /// G1b: prints the headless cost per 120 Hz step of the net and the flag (awake during a shot, idle, asleep).
    /// Informational only: no timing asserts (CI machines vary). Run with
    /// <c>dotnet test -c Release --filter ClothPerfTests --logger "console;verbosity=detailed"</c>.
    /// </summary>
    public class ClothPerfTests
    {
        const float Dt = 1f / 120f;
        readonly ITestOutputHelper _out;

        public ClothPerfTests(ITestOutputHelper output) { _out = output; }

        static double MsPerStep(Action<int> step, int warm, int steps)
        {
            for (int i = 0; i < warm; i++) step(i);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < steps; i++) step(warm + i);
            return sw.Elapsed.TotalMilliseconds / steps;
        }

        [Fact]
        public void PrintNetAndFlagCostPerStep()
        {
            var windy = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 6f, Turbulence = 0.6f }));
            var calm = new PhysicsEnvironment();

            // Net during a shot (awake, ball in contact), windy.
            var net = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), windy);
            net.RecomputeNormalsEachStep = false;
            for (int i = 0; i < 240; i++) net.Step(Dt, i * Dt);
            var ball = new BallSimulator(new BallParams(), windy);
            ball.Place(new Vector3(0f, 1.2f, 1f));
            ball.Kick(new Vector3(0f, 0f, -25f), Vector3.Zero);
            using (new ClothBallCoupling(net, ball))
            {
                double shot = MsPerStep(i => { float t = 2f + i * Dt; ball.Step(Dt, t); net.Step(Dt, t); }, 0, 240);
                _out.WriteLine($"net {net.ParticleCount} particles, shot (awake, windy): {shot:F3} ms/step");
            }

            // Net idle, ball far: awake (sleep off) vs asleep (sleep on, calm).
            var idle = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), windy);
            idle.RecomputeNormalsEachStep = false;
            double idleAwake = MsPerStep(i => idle.Step(Dt, i * Dt), 240, 1200);
            _out.WriteLine($"net idle, awake (windy): {idleAwake:F3} ms/step");

            var sleeper = ClothLayouts.CreateGoalNet("net", new GoalNetSpec(), ClothPresets.GoalNet(), calm);
            sleeper.AllowSleep = true;
            var far = new BallSimulator(new BallParams(), calm);
            far.Place(PitchGeometry.PenaltySpot + new Vector3(0f, 0.11f, 0f));
            using (new ClothBallCoupling(sleeper, far))
            {
                for (int i = 0; i < 120 * 12; i++) sleeper.Step(Dt, i * Dt);
                double asleep = MsPerStep(i => sleeper.Step(Dt, 12f + i * Dt), 0, 1200);
                _out.WriteLine($"net asleep (calm, ball on the spot): {asleep:F4} ms/step, sleeping = {sleeper.IsSleeping}");
            }

            var flag = ClothLayouts.CreateCornerFlag("flag", PitchGeometry.CornerPositiveX, 1.5f, 0.02f, 0.5f, 0.4f, 12, 10,
                                                     new Vector3(-1, 0, 1), ClothPresets.NylonFlag(), windy);
            flag.RecomputeNormalsEachStep = false;
            flag.AllowSleep = true;
            double flagMs = MsPerStep(i => flag.Step(Dt, i * Dt), 240, 1200);
            _out.WriteLine($"flag {flag.ParticleCount} particles (windy, awake): {flagMs:F3} ms/step, sleeping = {flag.IsSleeping}");
            Assert.False(flag.IsSleeping);
        }
    }
}
