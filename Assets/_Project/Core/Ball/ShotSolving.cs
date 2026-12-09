using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Physics;

namespace Fifini.Core.Ball
{
    public struct ShotRequest
    {
        /// <summary>Ball centre at kick time.</summary>
        public Vector3 Start;
        /// <summary>Point the ball centre should pass through (usually on the goal plane).</summary>
        public Vector3 Target;
        /// <summary>Desired launch speed, m/s (penalty ≈ 25, free kick ≈ 27, corner ≈ 22).</summary>
        public float Speed;
        /// <summary>Spin about the vertical axis (ω along +Y), rad/s. Magnus force = ω × v: for a ball moving toward +Z, positive spin curves it toward +X.</summary>
        public float SideSpin;
        /// <summary>Top spin (+) / back spin (−) about the horizontal axis perpendicular to the path, rad/s.</summary>
        public float TopSpin;
        /// <summary>Simulated time at the kick (the wind depends on it).</summary>
        public float StartTime;
        /// <summary>Normal of the plane on which the crossing point is measured (made horizontal). Zero = automatic:
        /// the horizontal direction from <see cref="Start"/> to <see cref="Target"/>. Pass −Z (toward the goal) to
        /// measure on the goal-line plane.</summary>
        public Vector3 PlaneNormal;

        /// <summary>Spin vector for this request: <see cref="SideSpin"/> along +Y plus <see cref="TopSpin"/> about the
        /// horizontal axis Y × (start→target), which makes positive top spin dip the ball.</summary>
        public Vector3 SpinVector()
        {
            Vector3 delta = Target - Start;
            Vector3 flat = new Vector3(delta.X, 0f, delta.Z);
            Vector3 side = flat.LengthSquared() > 1e-6f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, flat)) : Vector3.UnitX;
            return Vector3.UnitY * SideSpin + side * TopSpin;
        }
    }

    public sealed class ShotSolution
    {
        public Vector3 Velocity;
        public Vector3 AngularVelocity;
        public float FlightTime;
        /// <summary>Distance between where the simulated ball passes and the requested target, m.</summary>
        public float MissDistance;
        public bool Converged;
        /// <summary>Newton iterations used (0 for closed-form solvers).</summary>
        public int Iterations;
        /// <summary>Paths of every trial, for the "solver" debug view in the ball focus mode.</summary>
        public List<List<Vector3>> TrialPaths = new List<List<Vector3>>();
    }

    /// <summary>Computes the launch velocity and spin so the ball reaches the target. Implemented in B2.</summary>
    public interface IShotSolver
    {
        ShotSolution Solve(ShotRequest request, BallParams ball, PhysicsEnvironment environment);
    }

    /// <summary>
    /// Baseline solver: vacuum ballistics (no drag, no Magnus, no wind). Flight time T = distance / speed,
    /// v = (Δ − ½gT²) / T. Good enough to wire up set pieces; workstream B2 replaces it with an iterative
    /// shooting solver that includes drag, Magnus and wind.
    /// </summary>
    public sealed class BallisticShotSolver : IShotSolver
    {
        public ShotSolution Solve(ShotRequest r, BallParams ball, PhysicsEnvironment env)
        {
            Vector3 delta = r.Target - r.Start;
            float speed = MathF.Max(1f, r.Speed);
            float T = MathF.Max(0.05f, delta.Length() / speed);
            Vector3 v = (delta - 0.5f * env.Gravity * T * T) / T;

            Vector3 spin = r.SpinVector();

            var path = new List<Vector3>();
            for (int i = 0; i <= 30; i++)
            {
                float t = T * i / 30f;
                path.Add(r.Start + v * t + 0.5f * env.Gravity * t * t);
            }
            var sol = new ShotSolution { Velocity = v, AngularVelocity = spin, FlightTime = T, Converged = true };
            sol.TrialPaths.Add(path);
            return sol;
        }
    }
}
