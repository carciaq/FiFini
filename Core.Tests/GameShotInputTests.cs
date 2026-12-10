using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    /// <summary>G2a: swipe → <see cref="ShotIntent"/> (<see cref="SwipeShotMapper"/>) → launch (<see cref="ShotLaunchModel"/>).</summary>
    public class GameShotInputTests
    {
        readonly ITestOutputHelper _out;
        public GameShotInputTests(ITestOutputHelper output) { _out = output; }

        static readonly Vector3 PenaltyBall = new Vector3(0f, 0.11f, PitchGeometry.PenaltySpotDistance);

        /// <summary>A swipe from <paramref name="start"/> along <paramref name="chord"/> in <paramref name="duration"/> s,
        /// bulging sideways by <paramref name="bulge"/> × chord length (positive = to the left of the chord), sampled
        /// as a parabola at 60 Hz-like spacing.</summary>
        static ShotSwipe MakeSwipe(Vector2 chord, float duration, float bulge = 0f, int samples = 16, Vector2 start = default)
        {
            if (start == default) start = new Vector2(0.9f, 0.15f);
            var swipe = new ShotSwipe();
            float len = chord.Length();
            Vector2 left = len > 0f ? new Vector2(-chord.Y, chord.X) / len : Vector2.Zero;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)(samples - 1);
                float offset = 4f * bulge * len * t * (1f - t);
                swipe.Add(new SwipeSample(start + chord * t + left * offset, t * duration));
            }
            return swipe;
        }

        static ShotSwipe Mirror(ShotSwipe s, float axisX = 0.9f)
        {
            var m = new ShotSwipe();
            foreach (var p in s.Samples) m.Add(new SwipeSample(new Vector2(2f * axisX - p.Screen.X, p.Screen.Y), p.Time));
            return m;
        }

        static ShotLaunch Launch(ShotSwipe swipe, Vector3 ball, out ShotIntent intent)
        {
            var ctx = ShotContext.BehindBall(ball);
            intent = new SwipeShotMapper().Map(swipe, ctx);
            return new ShotLaunchModel().ToLaunch(intent, ctx, new BallParams());
        }

        static List<Vector3> Fly(Vector3 ball, ShotLaunch launch, float duration = 4f)
        {
            var state = new BallState(ball) { Velocity = launch.Velocity, AngularVelocity = launch.AngularVelocity };
            return BallSimulator.Predict(state, new BallParams(), new PhysicsEnvironment(), 0f, duration);
        }

        /// <summary>Where the predicted path crosses the goal line (z = 0), or null if it never does in the air.</summary>
        static Vector3? GoalLineCrossing(List<Vector3> path)
        {
            for (int i = 1; i < path.Count; i++)
            {
                Vector3 a = path[i - 1], b = path[i];
                if (a.Z > 0f && b.Z <= 0f) return Vector3.Lerp(a, b, a.Z / (a.Z - b.Z));
            }
            return null;
        }

        static bool InGoalMouth(Vector3 p, float r = 0.11f) =>
            MathF.Abs(p.X) < PitchGeometry.GoalWidth / 2f - r && p.Y > r * 0.5f && p.Y < PitchGeometry.GoalHeight - r;

        // ---------- mapper ----------

        [Fact]
        public void StraightSwipeHasNoSideSpin()
        {
            foreach (var chord in new[] { new Vector2(0f, 0.4f), new Vector2(0.12f, 0.35f), new Vector2(-0.2f, 0.3f) })
            {
                var launch = Launch(MakeSwipe(chord, 0.2f), PenaltyBall, out var intent);
                Assert.Equal(0f, intent.Curve);
                Assert.Equal(0f, launch.AngularVelocity.Y, 6);
            }
        }

        [Fact]
        public void SmallJitterCountsAsStraight()
        {
            var intent = new SwipeShotMapper().Map(MakeSwipe(new Vector2(0f, 0.4f), 0.2f, bulge: 0.005f),
                                                    ShotContext.BehindBall(PenaltyBall));
            Assert.Equal(0f, intent.Curve);
        }

        [Fact]
        public void MirroredSwipeGivesMirroredDirectionAndSpin()
        {
            var swipe = MakeSwipe(new Vector2(0.1f, 0.4f), 0.22f, bulge: 0.12f);
            var a = Launch(swipe, PenaltyBall, out var ia);
            var b = Launch(Mirror(swipe), PenaltyBall, out var ib);

            Assert.True(ia.Curve > 0.3f, $"curve {ia.Curve}");
            Assert.Equal(-ia.Curve, ib.Curve, 6);
            Assert.Equal(ia.Power, ib.Power, 6);
            Assert.Equal(ia.Lift, ib.Lift, 6);
            Assert.Equal(-ia.Direction.X, ib.Direction.X, 5);
            Assert.Equal(ia.Direction.Z, ib.Direction.Z, 5);

            // Ball on the centre line → the pitch mirror is x → −x. Velocity: X flips. Spin is an axial vector, so a
            // mirror in x keeps its X component and flips Y (side spin) and Z.
            Assert.Equal(-a.Velocity.X, b.Velocity.X, 4);
            Assert.Equal(a.Velocity.Y, b.Velocity.Y, 4);
            Assert.Equal(a.Velocity.Z, b.Velocity.Z, 4);
            Assert.Equal(-a.AngularVelocity.Y, b.AngularVelocity.Y, 4);
            Assert.Equal(a.AngularVelocity.X, b.AngularVelocity.X, 4);
            Assert.Equal(-a.AngularVelocity.Z, b.AngularVelocity.Z, 4);

            // And the flights are mirror images.
            var ca = GoalLineCrossing(Fly(PenaltyBall, a)).Value;
            var cb = GoalLineCrossing(Fly(PenaltyBall, b)).Value;
            Assert.Equal(-ca.X, cb.X, 3);
            Assert.Equal(ca.Y, cb.Y, 3);
        }

        [Fact]
        public void LongerAndFasterSwipesShootHarderWithin18To32()
        {
            var mapper = new SwipeShotMapper();
            var model = new ShotLaunchModel();
            var ctx = ShotContext.BehindBall(PenaltyBall);
            float Speed(Vector2 chord, float duration) =>
                model.ToLaunch(mapper.Map(MakeSwipe(chord, duration), ctx), ctx, new BallParams()).Velocity.Length();

            float shortSlow = Speed(new Vector2(0f, 0.15f), 0.4f);
            float longSlow = Speed(new Vector2(0f, 0.45f), 0.4f);
            float longFast = Speed(new Vector2(0f, 0.45f), 0.12f);
            _out.WriteLine($"short/slow {shortSlow:F1}, long/slow {longSlow:F1}, long/fast {longFast:F1} m/s");
            Assert.True(longSlow > shortSlow + 1f);
            Assert.True(longFast > longSlow + 1f);
            foreach (float s in new[] { shortSlow, longSlow, longFast })
                Assert.InRange(s, 18f - 1e-3f, 32f + 1e-3f);

            Assert.Equal(18f, model.SpeedFor(0f), 3);
            Assert.Equal(32f, model.SpeedFor(1f), 3);
        }

        [Fact]
        public void MoreVerticalTravelGivesMoreLift()
        {
            var ctx = ShotContext.BehindBall(PenaltyBall);
            var low = Launch(MakeSwipe(new Vector2(0f, 0.2f), 0.1f), PenaltyBall, out var il);
            var high = Launch(MakeSwipe(new Vector2(0f, 0.5f), 0.25f), PenaltyBall, out var ih);
            Assert.True(ih.Lift > il.Lift + 0.3f, $"{il.Lift} vs {ih.Lift}");
            float angleLow = MathF.Atan2(low.Velocity.Y, -low.Velocity.Z);
            float angleHigh = MathF.Atan2(high.Velocity.Y, -high.Velocity.Z);
            Assert.True(angleHigh > angleLow + 0.1f);

            // A sideways swipe of the same length goes up the screen less → lower.
            var side = new SwipeShotMapper().Map(MakeSwipe(new Vector2(0.3f, 0.4f), 0.25f), ctx);
            Assert.True(side.Lift < ih.Lift);
        }

        [Fact]
        public void SwipeDirectionAimsOnThePitch()
        {
            // Screen right of a camera behind a penalty is −X (the kicker's right).
            var intent = new SwipeShotMapper().Map(MakeSwipe(new Vector2(0.15f, 0.4f), 0.2f), ShotContext.BehindBall(PenaltyBall));
            Assert.True(intent.Direction.X < -0.2f);
            Assert.True(intent.Direction.Z < -0.8f);
            Assert.Equal(1f, intent.Direction.Length(), 4);
        }

        // ---------- spin sign, checked against the simulator ----------

        [Theory]
        [InlineData(0f, 22f)]
        [InlineData(-8f, 24f)]
        [InlineData(12f, 20f)]
        public void PositiveCurveBendsToTheKickersRight(float x, float z)
        {
            var ball = new Vector3(x, 0.11f, z);
            var ctx = ShotContext.BehindBall(ball);
            var model = new ShotLaunchModel();
            var p = new BallParams();
            Vector3 aim = ctx.AimForward;
            Vector3 kickersRight = new Vector3(aim.Z, 0f, -aim.X);
            if (x == 0f) Assert.True(kickersRight.X < -0.99f); // toward −X on a straight shot at goal

            float Lateral(float curve)
            {
                var l = model.ToLaunch(new ShotIntent { Direction = aim, Power = 0.5f, Curve = curve, Lift = 0.3f }, ctx, p);
                var path = Fly(ball, l, 1.2f);
                Vector3 end = path[path.Count - 1];
                return Vector3.Dot(end - ball, kickersRight);
            }

            float straight = Lateral(0f), right = Lateral(1f), left = Lateral(-1f);
            _out.WriteLine($"ball ({x}, {z}): curve −1 → {left:F2} m, 0 → {straight:F2} m, +1 → {right:F2} m");
            Assert.Equal(0f, straight, 2);
            Assert.True(right > 1f, $"right {right}");
            Assert.True(left < -1f, $"left {left}");
        }

        [Fact]
        public void LeftBulgingSwipeCurvesTowardMinusXAtGoal()
        {
            // A path bulging left of its chord hooks right at the end → positive curve → the ball bends toward −X.
            var swipe = MakeSwipe(new Vector2(0f, 0.4f), 0.2f, bulge: 0.15f);
            var launch = Launch(swipe, new Vector3(0f, 0.11f, 22f), out var intent);
            Assert.True(intent.Curve > 0f);
            Assert.True(launch.AngularVelocity.Y > 0f);
            var crossing = GoalLineCrossing(Fly(new Vector3(0f, 0.11f, 22f), launch)).Value;
            Assert.True(crossing.X < -0.5f, $"x {crossing.X}");
        }

        [Fact]
        public void LiftAddsTopSpinThatDips()
        {
            var model = new ShotLaunchModel();
            var ctx = ShotContext.BehindBall(PenaltyBall);
            var withSpin = model.ToLaunch(new ShotIntent { Direction = -Vector3.UnitZ, Power = 0.5f, Lift = 0.8f }, ctx, new BallParams());
            var noSpinModel = new ShotLaunchModel { MaxTopSpin = 0f };
            var noSpin = noSpinModel.ToLaunch(new ShotIntent { Direction = -Vector3.UnitZ, Power = 0.5f, Lift = 0.8f }, ctx, new BallParams());
            float yWith = GoalLineCrossing(Fly(PenaltyBall, withSpin)).Value.Y;
            float yWithout = GoalLineCrossing(Fly(PenaltyBall, noSpin)).Value.Y;
            Assert.True(yWith < yWithout - 0.05f, $"{yWith} vs {yWithout}");
        }

        // ---------- reference shots ----------

        [Fact]
        public void ReferencePenaltySwipeHitsTheGoalMouth()
        {
            // Quick, fairly short flick slightly to the right with a little bend.
            var swipe = MakeSwipe(new Vector2(0.06f, 0.35f), 0.18f, bulge: 0.04f);
            var launch = Launch(swipe, PenaltyBall, out var intent);
            var crossing = GoalLineCrossing(Fly(PenaltyBall, launch));
            _out.WriteLine($"intent power {intent.Power:F2} curve {intent.Curve:F2} lift {intent.Lift:F2}, " +
                           $"speed {launch.Velocity.Length():F1} m/s → {crossing}");
            Assert.True(crossing.HasValue);
            Assert.True(InGoalMouth(crossing.Value), crossing.ToString());
            Assert.InRange(launch.Velocity.Length(), 18f, 32f);
        }

        [Fact]
        public void ReferenceFreeKickSwipeHitsTheGoalMouth()
        {
            // 22 m out on the −X side (the kicker's right): aim slightly left of the goal centre and curl it back
            // right (positive curve) inside the far post.
            var ball = new Vector3(-6f, 0.11f, 22f);
            var swipe = MakeSwipe(new Vector2(-0.04f, 0.42f), 0.2f, bulge: 0.1f);
            var launch = Launch(swipe, ball, out var intent);
            var crossing = GoalLineCrossing(Fly(ball, launch));
            _out.WriteLine($"intent power {intent.Power:F2} curve {intent.Curve:F2} lift {intent.Lift:F2}, " +
                           $"speed {launch.Velocity.Length():F1} m/s → {crossing}");
            Assert.True(crossing.HasValue);
            Assert.True(InGoalMouth(crossing.Value), crossing.ToString());
        }

        // ---------- clamping ----------

        [Fact]
        public void ExtremeSwipesAreClampedToSensibleShots()
        {
            var ctx = ShotContext.BehindBall(PenaltyBall);
            var p = new BallParams();
            var swipes = new List<ShotSwipe>
            {
                MakeSwipe(new Vector2(0f, 5f), 0.001f),                 // absurdly long and fast
                MakeSwipe(new Vector2(3f, 0.1f), 0.05f, bulge: 2f),      // sideways, huge bend
                MakeSwipe(new Vector2(0f, -0.5f), 0.2f),                 // backwards
                MakeSwipe(new Vector2(0f, 0.4f), 0f),                    // zero duration
                MakeSwipe(new Vector2(0f, 0f), 0.2f),                    // tap
                MakeSwipe(new Vector2(-1e6f, 1e6f), 1e-6f, bulge: -50f), // overflow-ish
                new ShotSwipe(),
                null,
            };
            float maxAim = new SwipeShotMapper().MaxAimAngleDegrees * MathF.PI / 180f + 1e-4f;
            foreach (var swipe in swipes)
            {
                var intent = new SwipeShotMapper().Map(swipe, ctx);
                Assert.InRange(intent.Power, 0f, 1f);
                Assert.InRange(intent.Curve, -1f, 1f);
                Assert.InRange(intent.Lift, 0f, 1f);
                Assert.Equal(1f, intent.Direction.Length(), 4);
                Assert.Equal(0f, intent.Direction.Y);
                float aim = MathF.Acos(System.Math.Clamp(Vector3.Dot(intent.Direction, ctx.AimForward), -1f, 1f));
                Assert.True(aim <= maxAim, $"aim {aim}");

                var l = new ShotLaunchModel().ToLaunch(intent, ctx, p);
                float speed = l.Velocity.Length();
                Assert.InRange(speed, 18f - 1e-3f, 32f + 1e-3f);
                Assert.True(l.Velocity.Y >= 0f);
                Assert.True(MathF.Asin(l.Velocity.Y / speed) <= 28f * MathF.PI / 180f + 1e-4f);
                Assert.True(p.Radius * l.AngularVelocity.Length() / speed <= 0.4f + 1e-4f);
            }

            Assert.False(new SwipeShotMapper().IsShot(MakeSwipe(Vector2.Zero, 0.2f)));
            Assert.False(new SwipeShotMapper().IsShot(null));
            Assert.True(new SwipeShotMapper().IsShot(MakeSwipe(new Vector2(0f, 0.3f), 0.2f)));
        }

        [Fact]
        public void LaunchModelSanitizesBadIntentAndTunables()
        {
            var ctx = ShotContext.BehindBall(PenaltyBall);
            var bad = new ShotIntent { Direction = new Vector3(float.NaN, 0f, 0f), Power = 9f, Curve = float.PositiveInfinity, Lift = -3f };
            var model = new ShotLaunchModel { MaxSpeed = 1e9f, MaxSideSpin = float.NaN, MaxLaunchAngleDegrees = 500f };
            var l = model.ToLaunch(bad, ctx, null);
            Assert.True(float.IsFinite(l.Velocity.Length()) && float.IsFinite(l.AngularVelocity.Length()));
            Assert.InRange(l.Velocity.Length(), 0f, ShotLaunchModel.SpeedLimitHigh + 1e-3f);
            Assert.True(l.Velocity.Z < 0f); // fallback: toward the goal
        }

        [Fact]
        public void MappingIsDeterministic()
        {
            var ctx = ShotContext.BehindBall(new Vector3(5f, 0.11f, 20f));
            var swipe = MakeSwipe(new Vector2(-0.1f, 0.38f), 0.23f, bulge: -0.08f, samples: 23);
            var a = new SwipeShotMapper().Map(swipe, ctx);
            var b = new SwipeShotMapper().Map(swipe, ctx);
            Assert.Equal(a.Direction, b.Direction);
            Assert.Equal(a.Power, b.Power);
            Assert.Equal(a.Curve, b.Curve);
            Assert.Equal(a.Lift, b.Lift);
        }
    }
}
