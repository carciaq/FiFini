using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Math;
using Fifini.Core.Physics;

namespace Fifini.Core.Ball
{
    /// <summary>
    /// Inverse shot solver by iterative shooting. For a requested launch speed and spin it searches the launch
    /// direction (azimuth θ about +Y, measured from +Z toward +X, and elevation φ) so that the simulated ball —
    /// gravity, drag, Magnus, spin decay and the time-varying wind, integrated with exactly the same
    /// <see cref="BallSimulator.StepState"/> and time step as the live simulation — passes through the target.
    ///
    /// Residual: e(θ, φ) = crossing point on the target plane − target, in plane coordinates (lateral, vertical).
    /// Update: damped Newton with a forward-difference Jacobian, Δx = −J⁻¹e (gradient step if J is singular),
    /// step length clamped and halved until |e| decreases. Starts from the vacuum ballistic angle for the given
    /// speed; if nothing beats that guess it is returned (the fallback). Unreachable targets come back with
    /// <c>Converged = false</c> and the best attempt.
    /// </summary>
    public sealed class ShootingShotSolver : IShotSolver
    {
        /// <summary>Integration step, s. Must equal the live <c>SimClock.FixedDt</c> for centimetre accuracy.</summary>
        public float TimeStep = 1f / 120f;

        /// <summary>Maximum Newton iterations.</summary>
        public int MaxIterations = 20;

        /// <summary>Converged when the miss on the target plane is below this, m.</summary>
        public float Tolerance = 0.005f;

        /// <summary>Angle increment for the numerical Jacobian, rad.</summary>
        public float FiniteDifference = 1e-3f;

        /// <summary>Largest change of (θ, φ) per iteration, rad.</summary>
        public float MaxStep = 0.35f;

        /// <summary>Elevation limits, rad (−30° … 75°).</summary>
        public float MinElevation = -0.52f, MaxElevation = 1.31f;

        /// <summary>Ground height used to flag trajectories that would hit the grass before the target.</summary>
        public float GroundHeight = 0f;

        /// <summary>Simulations run by the last <see cref="Solve"/> call (iterations + Jacobian probes + line search).</summary>
        public int LastSimulationCount { get; private set; }

        struct Trial
        {
            public float Theta, Phi;
            public Vector2 Residual;
            public Vector3 Crossing;
            public float FlightTime;
            public bool Crossed, HitGround;
            public List<Vector3> Path;
            public float Miss => Residual.Length();
        }

        struct Frame
        {
            public Vector3 Start, Target, Normal, Lateral, Spin;
            public float Speed, StartTime, MaxTime;
        }

        /// <summary>Not solvable: a gentle pass toward the goal (−Z), marked not converged.</summary>
        static ShotSolution InvalidRequest(ShotRequest r)
        {
            float speed = float.IsFinite(r.Speed) ? System.Math.Clamp(r.Speed, 1f, 40f) : 10f;
            return new ShotSolution
            {
                Velocity = new Vector3(0f, 0f, -speed),
                AngularVelocity = Vector3.Zero,
                FlightTime = 0f,
                MissDistance = float.PositiveInfinity,
                Converged = false,
                Iterations = 0,
            };
        }

        public ShotSolution Solve(ShotRequest r, BallParams ball, PhysicsEnvironment env)
        {
            ball ??= new BallParams();
            env ??= new PhysicsEnvironment();
            LastSimulationCount = 0;

            Vector3 delta = r.Target - r.Start;
            Vector3 flat = new Vector3(delta.X, 0f, delta.Z);
            // Stage D: a non-finite request (NaN target, NaN speed) gets a harmless shot, never a NaN velocity.
            if (!VectorUtil.IsFinite(delta) || !VectorUtil.IsFinite(r.Start) || !float.IsFinite(r.Speed))
                return InvalidRequest(r);
            if (r.Speed <= 0.1f || flat.Length() < 0.5f)
                return new BallisticShotSolver().Solve(r, ball, env);

            var f = new Frame
            {
                Start = r.Start,
                Target = r.Target,
                Speed = r.Speed,
                Spin = r.SpinVector(),
                StartTime = r.StartTime,
            };
            Vector3 n = new Vector3(r.PlaneNormal.X, 0f, r.PlaneNormal.Z);
            n = n.LengthSquared() > 1e-8f ? Vector3.Normalize(n) : Vector3.Normalize(flat);
            if (Vector3.Dot(n, flat) < 0f) n = -n; // the ball must travel along +n to reach the plane
            f.Normal = n;
            f.Lateral = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, n));
            float along = Vector3.Dot(delta, n);
            f.MaxTime = MathF.Min(12f, 4f * along / r.Speed + 2f);

            // Initial guess: vacuum ballistics at the requested speed (low-angle branch), aimed straight at the target.
            float g = MathF.Max(0.01f, -env.Gravity.Y);
            float d = flat.Length(), h = delta.Y, s2 = r.Speed * r.Speed;
            float disc = s2 * s2 - g * (g * d * d + 2f * h * s2);
            float phi0 = disc >= 0f ? MathF.Atan((s2 - MathF.Sqrt(disc)) / (g * d)) : MathF.PI / 4f;
            float theta0 = MathF.Atan2(flat.X, flat.Z);

            var solution = new ShotSolution();
            var x = Simulate(f, theta0, ClampElevation(phi0), ball, env, true);
            solution.TrialPaths.Add(x.Path);
            var best = x;
            int iterations = 0;

            while (iterations < MaxIterations && x.Miss > Tolerance)
            {
                iterations++;
                float hd = FiniteDifference;
                var pt = Simulate(f, x.Theta + hd, x.Phi, ball, env, false);
                var pp = Simulate(f, x.Theta, ClampElevation(x.Phi + hd), ball, env, false);
                float dPhi = ClampElevation(x.Phi + hd) - x.Phi;
                if (MathF.Abs(dPhi) < 1e-6f) { pp = Simulate(f, x.Theta, x.Phi - hd, ball, env, false); dPhi = -hd; }

                // J = ∂e/∂(θ, φ)
                Vector2 jt = (pt.Residual - x.Residual) / hd;
                Vector2 jp = (pp.Residual - x.Residual) / dPhi;
                float det = jt.X * jp.Y - jp.X * jt.Y;
                float stepT, stepP;
                float jNorm = jt.LengthSquared() + jp.LengthSquared();
                if (MathF.Abs(det) > 1e-6f * MathF.Max(jNorm, 1e-6f))
                {
                    stepT = -(jp.Y * x.Residual.X - jp.X * x.Residual.Y) / det;
                    stepP = -(-jt.Y * x.Residual.X + jt.X * x.Residual.Y) / det;
                }
                else
                {
                    // Singular Jacobian (e.g. at the maximum-range elevation): steepest descent on ½|e|².
                    float scale = jNorm > 1e-9f ? 1f / jNorm : 0f;
                    stepT = -scale * Vector2.Dot(jt, x.Residual);
                    stepP = -scale * Vector2.Dot(jp, x.Residual);
                }
                float len = MathF.Sqrt(stepT * stepT + stepP * stepP);
                if (!float.IsFinite(len) || len < 1e-7f) break;
                if (len > MaxStep) { stepT *= MaxStep / len; stepP *= MaxStep / len; }

                // Damping: halve the step until the miss shrinks.
                Trial next = default;
                bool improved = false;
                float lambda = 1f;
                for (int ls = 0; ls < 6; ls++, lambda *= 0.5f)
                {
                    next = Simulate(f, x.Theta + lambda * stepT, ClampElevation(x.Phi + lambda * stepP), ball, env, true);
                    if (next.Miss < x.Miss) { improved = true; break; }
                }
                solution.TrialPaths.Add(next.Path);
                if (!improved) break; // stalled: the target is out of reach (or at the edge of it)
                x = next;
                if (x.Miss < best.Miss) best = x;
            }

            Vector3 v = f.Speed * Direction(best.Theta, best.Phi);
            solution.Velocity = v;
            solution.AngularVelocity = f.Spin;
            solution.FlightTime = best.FlightTime;
            solution.MissDistance = best.Crossed ? Vector3.Distance(best.Crossing, f.Target) : best.Miss;
            solution.Converged = best.Crossed && !best.HitGround && best.Miss <= Tolerance;
            solution.Iterations = iterations;
            return solution;
        }

        float ClampElevation(float phi) => System.Math.Clamp(phi, MinElevation, MaxElevation);

        static Vector3 Direction(float theta, float phi)
        {
            float c = MathF.Cos(phi);
            return new Vector3(c * MathF.Sin(theta), MathF.Sin(phi), c * MathF.Cos(theta));
        }

        /// <summary>
        /// Free flight from the start until the ball crosses the target plane. The ground is ignored so the
        /// residual stays continuous (a path that dips below the grass is only flagged). Residual = (lateral,
        /// vertical) offset of the crossing point. If the ball dies short of the plane, the vertical residual is
        /// the (negative) distance still missing when it sank through the target height — continuous with the
        /// crossing case at the boundary, and minimised by the furthest-reaching launch for unreachable targets.
        /// </summary>
        Trial Simulate(in Frame f, float theta, float phi, BallParams p, PhysicsEnvironment env, bool record)
        {
            LastSimulationCount++;
            var trial = new Trial { Theta = theta, Phi = phi };
            if (record) trial.Path = new List<Vector3>(256) { f.Start };

            var s = new BallState(f.Start) { Velocity = f.Speed * Direction(theta, phi), AngularVelocity = f.Spin };
            float dt = TimeStep;
            int maxSteps = (int)MathF.Ceiling(f.MaxTime / dt);
            float floor = GroundHeight + p.Radius - 0.005f;
            float stopBelow = MathF.Min(f.Target.Y, GroundHeight) - 3f;
            float distPrev = Vector3.Dot(s.Position - f.Target, f.Normal);
            Vector3 apex = s.Position;
            float apexDist = distPrev;
            bool sank = false;
            Vector3 sankAt = default;
            float sankDist = 0f;

            for (int k = 0; k < maxSteps; k++)
            {
                Vector3 prev = s.Position;
                BallSimulator.StepState(ref s, dt, f.StartTime + k * dt, p, env, out _);
                float dist = Vector3.Dot(s.Position - f.Target, f.Normal);

                if (distPrev < 0f && dist >= 0f)
                {
                    float a = distPrev / (distPrev - dist);
                    trial.Crossing = Vector3.Lerp(prev, s.Position, a);
                    trial.FlightTime = (k + a) * dt;
                    trial.Crossed = true;
                    if (trial.Crossing.Y < floor) trial.HitGround = true;
                    if (record) trial.Path.Add(trial.Crossing);
                    break;
                }
                if (s.Position.Y > apex.Y) { apex = s.Position; apexDist = dist; }
                if (!sank && prev.Y >= f.Target.Y && s.Position.Y < f.Target.Y)
                {
                    float a = (prev.Y - f.Target.Y) / (prev.Y - s.Position.Y);
                    sank = true;
                    sankAt = Vector3.Lerp(prev, s.Position, a);
                    sankDist = distPrev + a * (dist - distPrev);
                }
                if (s.Position.Y < floor) trial.HitGround = true;
                if (record && (k & 1) == 1) trial.Path.Add(s.Position);
                distPrev = dist;
                if (s.Position.Y < stopBelow || !VectorUtil.IsFinite(s.Position)) break;
            }

            if (trial.Crossed)
            {
                Vector3 off = trial.Crossing - f.Target;
                trial.Residual = new Vector2(Vector3.Dot(off, f.Lateral), off.Y);
            }
            else
            {
                trial.FlightTime = f.MaxTime;
                if (record) trial.Path.Add(s.Position);
                if (sank)
                    trial.Residual = new Vector2(Vector3.Dot(sankAt - f.Target, f.Lateral), sankDist);
                else // never even reached the target height: count the height deficit and the shortfall
                    trial.Residual = new Vector2(Vector3.Dot(apex - f.Target, f.Lateral), apex.Y - f.Target.Y + apexDist);
            }
            if (!float.IsFinite(trial.Residual.X) || !float.IsFinite(trial.Residual.Y)) trial.Residual = new Vector2(1e6f, 1e6f);
            return trial;
        }
    }
}
