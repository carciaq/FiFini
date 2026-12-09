using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.Time;

namespace Fifini.Core.Ball
{
    /// <summary>
    /// Ball flight and contacts: gravity, quadratic drag ½ρC_dA|v_rel|v_rel (relative to the wind), Magnus lift
    /// ½ρC_LA|v_rel|² (ω̂×v̂_rel), spin decay, bounce on the ground plane with restitution and spin–slip friction,
    /// rolling resistance, and impacts with static shapes (posts and crossbar as capsules).
    ///
    /// CONTRACT: workstream B2 owns the internals (better contact model, net coupling) but keeps public members.
    /// </summary>
    public sealed class BallSimulator : ISimulated, IReplayable
    {
        public BallSimulator(BallParams parameters, PhysicsEnvironment environment)
        {
            Params = parameters ?? new BallParams();
            Environment = environment ?? new PhysicsEnvironment();
            State = new BallState(new Vector3(0f, Params.Radius, 11f));
            Shape = new SphereShape { Radius = Params.Radius, Center = State.Position };
        }

        public BallParams Params { get; set; }
        public PhysicsEnvironment Environment { get; set; }
        public BallState State;
        public BallForces LastForces { get; private set; }

        /// <summary>Static obstacles (goal frame, flag pole). Cloth is coupled separately through <see cref="Shape"/>.</summary>
        public List<ICollisionShape> Obstacles { get; } = new List<ICollisionShape>();

        /// <summary>Sphere mirroring the ball, kept in sync every step. Add it to cloth colliders (net, flag).</summary>
        public SphereShape Shape { get; }

        public float GroundHeight = 0f;
        public bool OnGround { get; private set; }
        public string ReplayId => "ball";

        /// <summary>(contact point, normal, normal speed before impact)</summary>
        public event Action<Vector3, Vector3, float> Bounced;
        public event Action<BallState> Kicked;

        public void Place(Vector3 position)
        {
            State = new BallState(position);
            SyncShape();
        }

        /// <summary>Instantly sets velocity and spin, e.g. at the foot-contact animation event.</summary>
        public void Kick(Vector3 velocity, Vector3 angularVelocity)
        {
            State.Velocity = velocity;
            State.AngularVelocity = angularVelocity;
            OnGround = false;
            Kicked?.Invoke(State);
        }

        /// <summary>Adds an impulse (N·s) at the centre, e.g. the reaction of the net.</summary>
        public void ApplyImpulse(Vector3 impulse) => State.Velocity += impulse / Params.Mass;

        public void Step(float dt, float time)
        {
            StepState(ref State, dt, time, Params, Environment, out var forces);
            LastForces = forces;
            ResolveObstacles();
            ResolveGround(dt);
            IntegrateOrientation(dt);
            SyncShape();
        }

        /// <summary>Free flight (no contacts) for one step. Shared by the simulator, the predictor and solvers.</summary>
        public static void StepState(ref BallState s, float dt, float time, BallParams p, PhysicsEnvironment env,
                                     out BallForces forces)
        {
            Vector3 vRel = s.Velocity - env.WindAt(s.Position, time);
            float speed = vRel.Length();
            float rho = env.AirDensity * env.DragMultiplier;
            float area = p.CrossSectionArea;

            forces.Gravity = env.Gravity * p.Mass;
            forces.Drag = speed > VectorUtil.Epsilon ? -0.5f * rho * p.DragCoefficient * area * speed * vRel : Vector3.Zero;

            float omega = s.AngularVelocity.Length();
            forces.Magnus = Vector3.Zero;
            if (omega > VectorUtil.Epsilon && speed > 0.5f)
            {
                float spinRatio = p.Radius * omega / speed;
                float cl = p.MagnusScale / (2f + 1f / spinRatio);
                Vector3 dir = VectorUtil.SafeNormalize(Vector3.Cross(s.AngularVelocity, vRel));
                forces.Magnus = 0.5f * rho * cl * area * speed * speed * dir;
            }

            // semi-implicit Euler
            s.Velocity += forces.Total / p.Mass * dt;
            s.Position += s.Velocity * dt;
            s.AngularVelocity *= MathF.Max(0f, 1f - p.SpinDecay * dt);
        }

        void ResolveGround(float dt)
        {
            var p = Params;
            float pen = GroundHeight + p.Radius - State.Position.Y;
            if (pen < 0f) { OnGround = false; return; }

            var n = Vector3.UnitY;
            State.Position.Y = GroundHeight + p.Radius;
            float vn = Vector3.Dot(State.Velocity, n);
            float g = MathF.Abs(Environment.Gravity.Y);

            if (vn < -0.6f)
            {
                // Bounce: normal restitution + friction impulse at the contact point (couples spin and slide).
                float jn = -(1f + p.GroundRestitution) * vn * p.Mass;
                State.Velocity += n * (jn / p.Mass);
                ApplyContactFriction(n, p.GroundFriction * jn);
                Bounced?.Invoke(State.Position - n * p.Radius, n, -vn);
                OnGround = false;
            }
            else
            {
                // Rolling / sliding on the grass.
                OnGround = true;
                State.Velocity.Y = 0f;
                Vector3 vt = State.Velocity;
                float speed = vt.Length();
                float decel = p.RollingResistance * g * dt;
                State.Velocity = speed > decel ? vt * (1f - decel / speed) : Vector3.Zero;
                // roll without slipping: ω = n × v / r
                State.AngularVelocity = Vector3.Cross(n, State.Velocity) / p.Radius;
            }
        }

        void ApplyContactFriction(Vector3 n, float maxImpulse)
        {
            var p = Params;
            Vector3 r = -n * p.Radius;
            Vector3 vContact = State.Velocity + Vector3.Cross(State.AngularVelocity, r);
            Vector3 vt = vContact - n * Vector3.Dot(vContact, n);
            float slip = vt.Length();
            if (slip < VectorUtil.Epsilon) return;
            Vector3 t = vt / slip;
            // impulse that would stop slipping: slip / (1/m + r²/I)
            float jStop = slip / (1f / p.Mass + p.Radius * p.Radius / p.Inertia);
            float j = MathF.Min(jStop, maxImpulse);
            State.Velocity -= t * (j / p.Mass);
            State.AngularVelocity -= Vector3.Cross(r, t) * (j / p.Inertia);
        }

        void ResolveObstacles()
        {
            for (int i = 0; i < Obstacles.Count; i++)
            {
                if (!Obstacles[i].Intersect(State.Position, Params.Radius, out var n, out var depth)) continue;
                State.Position += n * depth;
                float vn = Vector3.Dot(State.Velocity, n);
                if (vn >= 0f) continue;
                float jn = -(1f + Params.FrameRestitution) * vn * Params.Mass;
                State.Velocity += n * (jn / Params.Mass);
                ApplyContactFriction(n, Obstacles[i].Friction * jn);
                Bounced?.Invoke(State.Position - n * Params.Radius, n, -vn);
            }
        }

        void IntegrateOrientation(float dt)
        {
            float w = State.AngularVelocity.Length();
            if (w < VectorUtil.Epsilon) return;
            var dq = Quaternion.CreateFromAxisAngle(State.AngularVelocity / w, w * dt);
            State.Orientation = Quaternion.Normalize(Quaternion.Concatenate(State.Orientation, dq));
        }

        void SyncShape()
        {
            Shape.Center = State.Position;
            Shape.Velocity = State.Velocity;
            Shape.Radius = Params.Radius;
        }

        /// <summary>Predicts the free-flight path (no obstacles; stops at the ground). Used by solvers and the keeper.</summary>
        public static List<Vector3> Predict(BallState start, BallParams p, PhysicsEnvironment env, float startTime,
                                            float duration, float dt = 1f / 120f, float groundHeight = 0f)
        {
            var path = new List<Vector3> { start.Position };
            var s = start;
            for (float t = 0f; t < duration; t += dt)
            {
                StepState(ref s, dt, startTime + t, p, env, out _);
                path.Add(s.Position);
                if (s.Position.Y < groundHeight + p.Radius && s.Velocity.Y < 0f) break;
            }
            return path;
        }

        // ---------- replay ----------
        public int StateSize => 13;

        public void WriteState(Span<float> d)
        {
            var s = State;
            d[0] = s.Position.X; d[1] = s.Position.Y; d[2] = s.Position.Z;
            d[3] = s.Velocity.X; d[4] = s.Velocity.Y; d[5] = s.Velocity.Z;
            d[6] = s.AngularVelocity.X; d[7] = s.AngularVelocity.Y; d[8] = s.AngularVelocity.Z;
            d[9] = s.Orientation.X; d[10] = s.Orientation.Y; d[11] = s.Orientation.Z; d[12] = s.Orientation.W;
        }

        public void ReadState(ReadOnlySpan<float> d)
        {
            State.Position = new Vector3(d[0], d[1], d[2]);
            State.Velocity = new Vector3(d[3], d[4], d[5]);
            State.AngularVelocity = new Vector3(d[6], d[7], d[8]);
            State.Orientation = new Quaternion(d[9], d[10], d[11], d[12]);
            SyncShape();
        }
    }
}
