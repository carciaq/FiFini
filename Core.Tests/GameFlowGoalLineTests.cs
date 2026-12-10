using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>G2c: goal-line crossing point (<see cref="ShotOutcomeTracker.GoalLinePoint"/>) → goal-mouth uv for the session.</summary>
    public class GameFlowGoalLineTests
    {
        const float R = 0.11f;

        [Fact]
        public void TryCrossPlaneZInterpolatesOnlyTowardTheGoal()
        {
            Assert.True(ShotOutcomeTracker.TryCrossPlaneZ(new Vector3(1f, 2f, 0.3f), new Vector3(2f, 1f, -0.1f), 0f, out var p));
            Assert.Equal(0f, p.Z);
            Assert.Equal(1.75f, p.X, 4);
            Assert.Equal(1.25f, p.Y, 4);

            // Moving away from the goal, or not reaching the plane: no crossing.
            Assert.False(ShotOutcomeTracker.TryCrossPlaneZ(new Vector3(0f, 1f, -0.1f), new Vector3(0f, 1f, 0.3f), 0f, out _));
            Assert.False(ShotOutcomeTracker.TryCrossPlaneZ(new Vector3(0f, 1f, 0.5f), new Vector3(0f, 1f, 0.1f), 0f, out _));
            // Landing exactly on the plane counts.
            Assert.True(ShotOutcomeTracker.TryCrossPlaneZ(new Vector3(0f, 1f, 0.5f), new Vector3(0f, 1f, 0f), 0f, out _));
        }

        [Fact]
        public void TrackerRecordsWhereAGoalCrossedTheLine()
        {
            var tracker = new ShotOutcomeTracker();
            tracker.Begin(null, null, R);
            Assert.False(tracker.CrossedGoalLine);

            // Straight line toward the top right of the goal, 0.25 m steps.
            var target = PitchGeometry.GoalMouthPoint(0.8f, 0.7f, R);
            var start = target + new Vector3(0f, 0f, 2f);
            Vector3 prev = start;
            ShotOutcome outcome = ShotOutcome.None;
            for (int i = 1; i <= 12 && outcome == ShotOutcome.None; i++)
            {
                Vector3 cur = start + new Vector3(0f, 0f, -0.25f * i);
                outcome = tracker.Update(prev, cur, new Vector3(0f, 0f, -25f), false);
                prev = cur;
            }
            Assert.Equal(ShotOutcome.Goal, outcome);
            Assert.True(tracker.CrossedGoalLine);
            Assert.Equal(0f, tracker.GoalLinePoint.Z);
            var uv = GoalZone.ToGoalMouthUv(tracker.GoalLinePoint, R);
            Assert.Equal(0.8f, uv.X, 3);
            Assert.Equal(0.7f, uv.Y, 3);
            Assert.True(LevelCatalog.TopCornerPositiveX().Contains(uv));

            var result = ShotResult.Goal(uv);
            Assert.True(GameSession.CountsForTarget(
                new LevelDefinition { Target = new LevelTarget { Zone = LevelCatalog.TopCornerPositiveX() } }, result));

            tracker.Begin(null, null, R);
            Assert.False(tracker.CrossedGoalLine);
        }

        [Fact]
        public void InterpolatedCrossingMatchesAFineStepFlight()
        {
            // A curling free kick flown at 120 Hz: the point interpolated across z = 0 is close to the same flight
            // integrated 10× finer (the difference is the integrator's step error, a few cm, far below a zone edge).
            var p = new BallParams();
            var env = new PhysicsEnvironment();
            var start = new Vector3(-4f, R, 22f);
            var state = new BallState(start) { Velocity = new Vector3(3.5f, 6f, -24f), AngularVelocity = new Vector3(0f, -30f, 0f) };
            var tracker = new ShotOutcomeTracker();
            tracker.Begin(null, null, R);

            Vector3 prev = state.Position;
            float dt = 1f / 120f;
            for (int i = 0; i < 600 && !tracker.Decided; i++)
            {
                BallSimulator.StepState(ref state, dt, i * dt, p, env, out _);
                tracker.Update(prev, state.Position, state.Velocity, false);
                prev = state.Position;
            }
            Assert.True(tracker.CrossedGoalLine);

            // Same flight at 1200 Hz, read the point closest to z = 0.
            var fine = new BallState(start) { Velocity = new Vector3(3.5f, 6f, -24f), AngularVelocity = new Vector3(0f, -30f, 0f) };
            Vector3 finePrev = fine.Position, finePoint = default;
            for (int i = 0; i < 6000; i++)
            {
                BallSimulator.StepState(ref fine, dt / 10f, i * dt / 10f, p, env, out _);
                if (ShotOutcomeTracker.TryCrossPlaneZ(finePrev, fine.Position, 0f, out finePoint)) break;
                finePrev = fine.Position;
            }
            Assert.True(Vector3.Distance(finePoint, tracker.GoalLinePoint) < 0.1f,
                        $"coarse {tracker.GoalLinePoint} vs fine {finePoint}");
        }

        [Fact]
        public void LevelSweepHelperAgreesWithTheTrackerForAGoal()
        {
            var level = new LevelDefinition { Id = "p", Type = SetPieceType.Penalty, WindSpeed = 0f };
            var start = LevelShotTuning.BallCentre(level, R);
            Assert.Equal(new Vector3(0f, R, PitchGeometry.PenaltySpotDistance), start);
            var launch = new ShotLaunchModel().ToLaunch(new ShotIntent { Direction = -Vector3.UnitZ, Power = 0.5f, Lift = 0.2f },
                                                        ShotContext.BehindBall(start), new BallParams());
            Assert.True(LevelShotTuning.TryGoalLineCrossing(launch, start, new BallParams(), new PhysicsEnvironment(), out var point));
            Assert.True(LevelShotTuning.InsideGoalMouth(GoalZone.ToGoalMouthUv(point, R)));
        }
    }
}
