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
    public class ShotSolverSweepTests
    {
        readonly ITestOutputHelper _out;
        public ShotSolverSweepTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void RandomGoalMouthShotsConverge()
        {
            // The test-kick key in Unity does exactly this: random target, random curl, penalty-area distances.
            var rng = new Random(1234);
            var p = new BallParams();
            var env = new PhysicsEnvironment(new NoiseWindField(new WindSettings { Speed = 9f, DirectionDegrees = 135f }));
            var solver = new ShootingShotSolver();
            int converged = 0, total = 200, maxIter = 0;
            float worst = 0f;
            for (int i = 0; i < total; i++)
            {
                float dist = 9f + 21f * (float)rng.NextDouble();
                float ang = (float)(rng.NextDouble() - 0.5) * 1.6f;
                var r = new ShotRequest
                {
                    Start = new Vector3(dist * MathF.Sin(ang), p.Radius, dist * MathF.Cos(ang)),
                    Target = PitchGeometry.GoalMouthPoint(0.05f + 0.9f * (float)rng.NextDouble(), 0.1f + 0.8f * (float)rng.NextDouble()),
                    Speed = 20f + 10f * (float)rng.NextDouble(),
                    SideSpin = (float)(rng.NextDouble() * 2 - 1) * 50f,
                    TopSpin = (float)(rng.NextDouble() * 2 - 1) * 15f,
                    StartTime = (float)rng.NextDouble() * 60f,
                    PlaneNormal = -Vector3.UnitZ,
                };
                var sol = solver.Solve(r, p, env);
                if (sol.Converged) converged++;
                else _out.WriteLine($"miss {sol.MissDistance:F3} from {r.Start} to {r.Target} speed {r.Speed:F1} spin {r.SideSpin:F0}");
                maxIter = System.Math.Max(maxIter, sol.Iterations);
                if (sol.Converged) worst = MathF.Max(worst, sol.MissDistance);
            }
            _out.WriteLine($"{converged}/{total} converged, max iterations {maxIter}, worst converged miss {worst * 1000:F2} mm");
            Assert.True(converged >= total * 0.98, $"{converged}/{total}");
            Assert.True(maxIter <= 20);
        }
    }
}
