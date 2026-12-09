using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;
using Xunit;
using Xunit.Abstractions;

namespace Fifini.Core.Tests
{
    public class ShotSolverTests
    {
        const float Dt = 1f / 120f;
        readonly ITestOutputHelper _out;

        public ShotSolverTests(ITestOutputHelper output) { _out = output; }

        static PhysicsEnvironment Windy(float speed = 6f, float direction = 70f) =>
            new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = speed, DirectionDegrees = direction }));

        /// <summary>Kicks a full <see cref="BallSimulator"/> (with the goal frame) and returns where its centre crosses
        /// the request's target plane.</summary>
        static Vector3 CrossingInFullSimulation(ShotRequest r, ShotSolution sol, BallParams p, PhysicsEnvironment env)
        {
            var b = new BallSimulator(p, env);
            GoalFrame.Create().AddTo(b);
            b.Place(r.Start);
            b.Kick(sol.Velocity, sol.AngularVelocity);
            Vector3 n = r.PlaneNormal.LengthSquared() > 0 ? r.PlaneNormal : r.Target - r.Start;
            n = Vector3.Normalize(new Vector3(n.X, 0, n.Z));
            if (Vector3.Dot(n, r.Target - r.Start) < 0) n = -n;
            float prevDist = Vector3.Dot(b.State.Position - r.Target, n);
            for (int k = 0; k < 2400; k++)
            {
                Vector3 prev = b.State.Position;
                b.Step(Dt, r.StartTime + k * Dt);
                float dist = Vector3.Dot(b.State.Position - r.Target, n);
                if (prevDist < 0 && dist >= 0) return Vector3.Lerp(prev, b.State.Position, prevDist / (prevDist - dist));
                prevDist = dist;
            }
            return new Vector3(float.NaN);
        }

        void AssertHits(ShotRequest r, PhysicsEnvironment env, float maxIterations = 20)
        {
            var p = new BallParams();
            var solver = new ShootingShotSolver();
            var sol = solver.Solve(r, p, env);
            var hit = CrossingInFullSimulation(r, sol, p, env);
            float miss = Vector3.Distance(hit, r.Target);
            _out.WriteLine($"iterations {sol.Iterations}, sims {solver.LastSimulationCount}, solver miss {sol.MissDistance * 100:F2} cm, " +
                           $"full-sim miss {miss * 100:F2} cm, |v| {sol.Velocity.Length():F2}, T {sol.FlightTime:F3} s, v {sol.Velocity}");
            Assert.True(sol.Converged, $"not converged, miss {sol.MissDistance}");
            Assert.InRange(sol.Iterations, 0, (int)maxIterations);
            Assert.InRange(sol.Velocity.Length(), r.Speed - 1e-3f, r.Speed + 1e-3f);
            Assert.True(miss < 0.02f, $"full simulation crossed at {hit}, target {r.Target} (miss {miss * 100:F1} cm)");
            Assert.Equal(sol.Iterations + 1, sol.TrialPaths.Count);
        }

        [Fact]
        public void PenaltyWithSpinAndWindHitsTopCorner()
        {
            var p = new BallParams();
            AssertHits(new ShotRequest
            {
                Start = PitchGeometry.PenaltySpot + new Vector3(0, p.Radius, 0),
                Target = PitchGeometry.GoalMouthPoint(0.92f, 0.85f),
                Speed = 25f, SideSpin = -20f, TopSpin = 10f, StartTime = 3.7f,
                PlaneNormal = -Vector3.UnitZ,
            }, Windy());
        }

        [Fact]
        public void CurledFreeKickFrom25MetresHitsFarCorner()
        {
            var p = new BallParams();
            // 25 m from the centre of the goal, left of centre; curls around the wall into the far top corner.
            var start = new Vector3(-7f, p.Radius, 24f);
            Assert.InRange(new Vector2(start.X, start.Z).Length(), 24.5f, 25.5f);
            AssertHits(new ShotRequest
            {
                Start = start,
                Target = PitchGeometry.GoalMouthPoint(0.95f, 0.85f),
                Speed = 27f, SideSpin = 55f, StartTime = 12.3f,
                PlaneNormal = -Vector3.UnitZ,
            }, Windy(8f, 200f));
        }

        [Fact]
        public void InswingingCornerReachesHeaderPoint()
        {
            var p = new BallParams();
            var corner = PitchGeometry.CornerPositiveX + new Vector3(-0.4f, p.Radius, 0.4f);
            AssertHits(new ShotRequest
            {
                Start = corner,
                Target = new Vector3(1.5f, 2.1f, 6.5f), // near post edge of the 6-yard box, head height
                Speed = 24f, SideSpin = -45f, StartTime = 0.5f, // ω = −Y with v ≈ −X curls toward the goal (−Z)
            }, Windy(10f, 300f));
        }

        [Fact]
        public void CurveActuallyBendsTheSolvedPath()
        {
            // With side spin the solver must aim away from the target and let Magnus bring the ball back.
            var p = new BallParams();
            var r = new ShotRequest
            {
                Start = new Vector3(0, p.Radius, 25f), Target = new Vector3(0, 1.5f, 0), Speed = 27f, SideSpin = 50f,
                PlaneNormal = -Vector3.UnitZ,
            };
            var sol = new ShootingShotSolver().Solve(r, p, new PhysicsEnvironment());
            Assert.True(sol.Converged);
            // ω = +Y, v ≈ −Z → Magnus toward −X, so the launch must point toward +X.
            Assert.True(sol.Velocity.X > 0.5f, $"vx = {sol.Velocity.X}");
        }

        [Fact]
        public void UnreachableTargetReturnsBestAttemptNotConverged()
        {
            var p = new BallParams();
            var r = new ShotRequest
            {
                Start = new Vector3(0, p.Radius, 60f), Target = PitchGeometry.GoalMouthPoint(0.5f, 0.5f), Speed = 12f,
                PlaneNormal = -Vector3.UnitZ,
            };
            var solver = new ShootingShotSolver();
            var sol = solver.Solve(r, p, new PhysicsEnvironment());
            Assert.False(sol.Converged);
            Assert.True(sol.MissDistance > 1f);
            Assert.True(float.IsFinite(sol.Velocity.X) && float.IsFinite(sol.Velocity.Y) && float.IsFinite(sol.Velocity.Z));
            Assert.InRange(sol.Velocity.Length(), 11.99f, 12.01f);
            Assert.NotEmpty(sol.TrialPaths);
            Assert.InRange(sol.Iterations, 0, 20);
            // The best attempt is the furthest-reaching one: roughly the 35–45° max-range elevation with drag.
            float elevation = MathF.Asin(sol.Velocity.Y / sol.Velocity.Length()) * 180f / MathF.PI;
            Assert.InRange(elevation, 25f, 50f);
        }

        [Fact]
        public void SolverMatchesBallisticInVacuumWithoutSpin()
        {
            var p = new BallParams();
            var env = new PhysicsEnvironment { DragMultiplier = 0f };
            var r = new ShotRequest
            {
                Start = PitchGeometry.PenaltySpot + new Vector3(0, p.Radius, 0),
                Target = PitchGeometry.GoalMouthPoint(0.1f, 0.3f), Speed = 22f, PlaneNormal = -Vector3.UnitZ,
            };
            var sol = new ShootingShotSolver().Solve(r, p, env);
            Assert.True(sol.Converged);
            Assert.InRange(sol.Iterations, 0, 3); // the vacuum guess is already (almost) exact
        }

        [Fact]
        public void TrialPathsStartAtTheKickAndEndOnThePlane()
        {
            var p = new BallParams();
            var r = new ShotRequest
            {
                Start = PitchGeometry.PenaltySpot + new Vector3(0, p.Radius, 0),
                Target = PitchGeometry.GoalMouthPoint(0.2f, 0.7f), Speed = 26f, SideSpin = 30f, PlaneNormal = -Vector3.UnitZ,
            };
            var sol = new ShootingShotSolver().Solve(r, p, Windy());
            Assert.True(sol.Converged);
            foreach (var path in sol.TrialPaths)
            {
                Assert.True(path.Count > 5);
                Assert.Equal(r.Start, path[0]);
            }
            var final = sol.TrialPaths[sol.TrialPaths.Count - 1];
            Assert.True(Vector3.Distance(final[final.Count - 1], r.Target) < 0.01f);
        }

        [Fact]
        public void DegenerateRequestFallsBackToBallistic()
        {
            var p = new BallParams();
            var r = new ShotRequest { Start = new Vector3(0, p.Radius, 5), Target = new Vector3(0, 3, 5), Speed = 10f };
            var sol = new ShootingShotSolver().Solve(r, p, new PhysicsEnvironment());
            Assert.NotNull(sol);
            Assert.True(float.IsFinite(sol.Velocity.Y));
        }
    }
}
