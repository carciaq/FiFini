using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>G3b: game-feel helpers (frame contact, impact gain, envelopes, placeholder sounds).</summary>
    public class GameFeelTests
    {
        const float PostR = PitchGeometry.PostDiameter / 2f;
        static readonly float PostX = PitchGeometry.GoalWidth / 2f + PostR;
        static readonly float BarY = PitchGeometry.GoalHeight + PostR;

        [Fact]
        public void FrameContactRecognisesPostsAndCrossbar()
        {
            // Inner face of each post at mid height, front face of the post, underside and front of the bar.
            Assert.True(GameFeelMath.IsGoalFrameContact(new Vector3(PostX - PostR, 1.2f, 0f)));
            Assert.True(GameFeelMath.IsGoalFrameContact(new Vector3(-(PostX - PostR), 1.2f, 0f)));
            Assert.True(GameFeelMath.IsGoalFrameContact(new Vector3(PostX, 0.5f, PostR)));
            Assert.True(GameFeelMath.IsGoalFrameContact(new Vector3(1f, BarY - PostR, 0f)));
            Assert.True(GameFeelMath.IsGoalFrameContact(new Vector3(-2.5f, BarY, PostR)));
        }

        [Fact]
        public void FrameContactRejectsGroundWallAndNetPoints()
        {
            Assert.False(GameFeelMath.IsGoalFrameContact(new Vector3(0f, 0f, 11f)));             // ground bounce
            Assert.False(GameFeelMath.IsGoalFrameContact(new Vector3(PostX, 0f, 0f)));           // ground at the post foot
            Assert.False(GameFeelMath.IsGoalFrameContact(new Vector3(0.5f, 1.2f, 9.15f)));       // wall player
            Assert.False(GameFeelMath.IsGoalFrameContact(new Vector3(0f, 1.2f, -1.5f)));         // in the net
            Assert.False(GameFeelMath.IsGoalFrameContact(new Vector3(0f, 1.2f, 0f)));            // goal mouth centre
            Assert.False(GameFeelMath.IsGoalFrameContact(new Vector3(float.NaN, 1f, 0f)));
        }

        [Fact]
        public void FrameContactMatchesRealBallBouncesOffTheFrame()
        {
            // A ball shot straight at the right post bounces off it: every Bounced point there is a frame contact.
            var ball = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            GoalFrame.Create().AddTo(ball);
            int frameHits = 0, others = 0;
            ball.Bounced += (p, n, s) => { if (GameFeelMath.IsGoalFrameContact(p)) frameHits++; else others++; };
            ball.Place(new Vector3(PostX, 1.2f, 6f));
            ball.Kick(new Vector3(0f, 2.5f, -22f), Vector3.Zero);
            for (int i = 0; i < 120; i++) ball.Step(1f / 120f, i / 120f);
            Assert.True(frameHits >= 1);

            // A shot at the crossbar.
            var ball2 = new BallSimulator(new BallParams(), new PhysicsEnvironment());
            GoalFrame.Create().AddTo(ball2);
            int barHits = 0;
            ball2.Bounced += (p, n, s) => { if (GameFeelMath.IsGoalFrameContact(p) && p.Y > 2f) barHits++; };
            ball2.Place(new Vector3(0.5f, BarY, 0.8f));
            ball2.Kick(new Vector3(0f, 0f, -20f), Vector3.Zero);
            for (int i = 0; i < 30; i++) ball2.Step(1f / 120f, i / 120f);
            Assert.True(barHits >= 1);
        }

        [Fact]
        public void ImpactGainIsZeroBelowThresholdAndMonotonic()
        {
            Assert.Equal(0f, GameFeelMath.ImpactGain(0.5f, 1f, 20f));
            Assert.Equal(0f, GameFeelMath.ImpactGain(float.NaN, 1f, 20f));
            float prev = 0f;
            for (float s = 1f; s <= 30f; s += 0.5f)
            {
                float g = GameFeelMath.ImpactGain(s, 1f, 20f, 0.2f);
                Assert.InRange(g, 0.2f, 1f);
                Assert.True(g >= prev);
                prev = g;
            }
            Assert.Equal(1f, GameFeelMath.ImpactGain(25f, 1f, 20f), 5);
        }

        [Fact]
        public void EnvelopeRisesHoldsAndEnds()
        {
            var env = new GameFeelEnvelope(0.1f, 0.4f, 0.2f);
            Assert.False(env.Active);
            env.Start();
            Assert.True(env.Active);
            Assert.Equal(0f, env.Value, 4);
            Assert.InRange(env.Advance(0.05f), 0.3f, 0.7f);
            Assert.Equal(1f, env.Advance(0.1f), 4);          // t = 0.15 (hold)
            Assert.Equal(1f, env.Advance(0.3f), 4);          // t = 0.45
            float rel = env.Advance(0.15f);                   // t = 0.6 (release)
            Assert.InRange(rel, 0.05f, 0.95f);
            Assert.Equal(0f, env.Advance(0.2f));              // t = 0.8 > 0.7
            Assert.False(env.Active);
            // Non-finite / negative deltas do not move it.
            env.Start();
            env.Advance(float.NaN);
            env.Advance(-1f);
            Assert.Equal(0f, env.Elapsed);
        }

        [Fact]
        public void EnvelopeRestartIsContinuousAndStopEndsIt()
        {
            var env = new GameFeelEnvelope(0.1f, 0.4f, 0.2f);
            env.Start();
            env.Advance(0.2f);
            Assert.Equal(1f, env.Value, 4);
            env.Start();                                       // restart from the current value: no drop to 0
            Assert.Equal(1f, env.Value, 4);
            env.Stop();
            Assert.False(env.Active);
            Assert.Equal(0f, env.Value);
        }

        [Fact]
        public void SlowMotionFromEnvelopeAlwaysReturnsToRealTime()
        {
            const float target = 0.35f;
            var env = new GameFeelEnvelope(0.08f, 0.45f, 0.25f);
            env.Start();
            float min = 1f, last = 0f;
            for (int i = 0; i < 200 && env.Active; i++)
            {
                float v = env.Advance(1f / 60f);
                last = 1f + (target - 1f) * v;
                min = MathF.Min(min, last);
            }
            Assert.False(env.Active);
            Assert.Equal(target, min, 2);
            Assert.Equal(1f, last, 4);
        }

        [Fact]
        public void PlaceholderSoundsAreFiniteNormalisedAndDeterministic()
        {
            foreach (var sound in GameFeelSynth.All)
            {
                var a = GameFeelSynth.Render(sound, 22050);
                Assert.Equal(GameFeelSynth.SampleCount(sound, 22050), a.Length);
                float peak = 0f;
                foreach (float s in a)
                {
                    Assert.True(float.IsFinite(s));
                    peak = MathF.Max(peak, MathF.Abs(s));
                }
                Assert.InRange(peak, 0.3f, 1f);
                Assert.Equal(a, GameFeelSynth.Render(sound, 22050));
                Assert.False(string.IsNullOrEmpty(GameFeelSynth.FileName(sound)));
            }
            Assert.Equal(Enum.GetValues(typeof(GameFeelSound)).Length, GameFeelSynth.All.Length);
        }

        [Fact]
        public void OneShotsStartAndEndSilentAndTheCrowdLoopIsSeamless()
        {
            foreach (var sound in GameFeelSynth.All)
            {
                var b = GameFeelSynth.Render(sound);
                if (GameFeelSynth.Loops(sound))
                {
                    // The jump across the loop point is no bigger than a typical sample-to-sample step.
                    float seam = MathF.Abs(b[0] - b[b.Length - 1]);
                    float maxStep = 0f;
                    for (int i = 1; i < b.Length; i++) maxStep = MathF.Max(maxStep, MathF.Abs(b[i] - b[i - 1]));
                    Assert.True(seam <= maxStep + 1e-6f, $"seam {seam} > max step {maxStep}");
                }
                else
                {
                    Assert.True(MathF.Abs(b[0]) < 0.05f, $"{sound} starts with a click");
                    Assert.True(MathF.Abs(b[b.Length - 1]) < 0.05f, $"{sound} ends with a click");
                }
            }
        }
    }
}
