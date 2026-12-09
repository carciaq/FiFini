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
    /// ½ρC_LA|v_rel|² (ω̂×v̂_rel), exponential spin decay, and contacts:
    /// <list type="bullet">
    /// <item>Ground bounce: normal restitution plus a Coulomb friction impulse at the contact point, which couples
    /// spin and slide (back spin checks the ball, top spin makes it skid on).</item>
    /// <item>Ground contact below <see cref="BallParams.BounceThreshold"/>: kinetic friction while the contact
    /// point slips (a skidding ball picks up rolling spin), then rolling without slipping with rolling resistance;
    /// spin about the vertical decays with <see cref="BallParams.GroundSpinDamping"/>.</item>
    /// <item>Static/moving shapes (posts, crossbar, flag pole, limbs): swept test along the step so a 35 m/s ball
    /// cannot tunnel through a 12 cm post, restitution and friction relative to the shape's surface velocity.</item>
    /// </list>
    ///
    /// CONTRACT: workstream B2 owns the internals (better contact model, net coupling) but keeps public members.
    /// </summary>
    public sealed class BallSimulator : ISimulated, IReplayable
    {
        /// <summary>Slip speed (m/s) under which a ball on the grass is considered to roll without slipping.</summary>
        const float RollingSlip = 0.05f;

        public BallSimulator(BallParams parameters, PhysicsEnvironment environment)
        {
            Params = parameters ?? new BallParams();
            Environment = environment ?? new PhysicsEnvironment();
            State = new BallState(new Vector3(0f, Params.Radius, 11f));
            PreviousState = State;
            Shape = new SphereShape { Radius = Params.Radius, Center = State.Position };
        }

        public BallParams Params { get; set; }
        public PhysicsEnvironment Environment { get; set; }
        public BallState State;

        /// <summary>State at the start of the last step (equal to <see cref="State"/> after a teleport). Renderers
        /// interpolate between this and <see cref="State"/> with <c>SimClock.Alpha</c>.</summary>
        public BallState PreviousState;

        public BallForces LastForces { get; private set; }

        /// <summary>Static obstacles (goal frame, flag pole). Cloth is coupled separately through <see cref="Shape"/>.</summary>
        public List<ICollisionShape> Obstacles { get; } = new List<ICollisionShape>();

        /// <summary>Sphere mirroring the ball, kept in sync every step. Add it to cloth colliders (net, flag).</summary>
        public SphereShape Shape { get; }

        public float GroundHeight = 0f;
        public bool OnGround { get; private set; }

        /// <summary>True while the ball touches the grass and its contact point does not slip.</summary>
        public bool Rolling { get; private set; }

        public string ReplayId => "ball";

        /// <summary>(contact point, normal, normal speed before impact)</summary>
        public event Action<Vector3, Vector3, float> Bounced;
        public event Action<BallState> Kicked;

        public void Place(Vector3 position)
        {
            State = new BallState(position);
            PreviousState = State;
            OnGround = position.Y <= GroundHeight + Params.Radius + 1e-4f;
            Rolling = false;
            LastForces = default;
            SyncShape();
        }

        /// <summary>Instantly sets velocity and spin, e.g. at the foot-contact animation event.</summary>
        public void Kick(Vector3 velocity, Vector3 angularVelocity)
        {
            State.Velocity = velocity;
            State.AngularVelocity = angularVelocity;
            OnGround = false;
            Rolling = false;
            SyncShape();
            Kicked?.Invoke(State);
        }

        /// <summary>Adds an impulse (N·s) at the centre, e.g. the reaction of the net.</summary>
        public void ApplyImpulse(Vector3 impulse)
        {
            State.Velocity += impulse / Params.Mass;
            Shape.Velocity = State.Velocity;
        }

        public void Step(float dt, float time)
        {
            if (!(dt > 0f) || !float.IsFinite(dt)) return;
            PreviousState = State;
            Vector3 from = State.Position;
            StepState(ref State, dt, time, Params, Environment, out var forces);
            LastForces = forces;
            ResolveObstacles(from);
            ResolveGround(dt);
            IntegrateOrientation(dt);
            if (!IsFinite(State)) Recover();
            SyncShape();
        }

        /// <summary>Number of steps in which a non-finite value was detected and the ball was put back (Stage D).</summary>
        public int RecoveryCount { get; private set; }

        /// <summary>The last finite position, where a ball with a non-finite state is put back at rest.</summary>
        Vector3 _lastFinitePosition = new Vector3(0f, 0.11f, 11f);

        static bool IsFinite(in BallState s) =>
            VectorUtil.IsFinite(s.Position) && VectorUtil.IsFinite(s.Velocity) && VectorUtil.IsFinite(s.AngularVelocity)
            && float.IsFinite(s.Orientation.X) && float.IsFinite(s.Orientation.Y) && float.IsFinite(s.Orientation.Z)
            && float.IsFinite(s.Orientation.W);

        /// <summary>NaN/∞ guard: never let a bad value spread to the net, the replay or the camera.</summary>
        void Recover()
        {
            RecoveryCount++;
            Vector3 p = IsFinite(PreviousState) ? PreviousState.Position : _lastFinitePosition;
            p.Y = MathF.Max(p.Y, GroundHeight + Params.Radius);
            State = new BallState(p);
            PreviousState = State;
            LastForces = default;
            OnGround = p.Y <= GroundHeight + Params.Radius + 1e-4f;
            Rolling = false;
        }

        /// <summary>Aerodynamic + gravity forces on a ball in state <paramref name="s"/> at time <paramref name="time"/>.</summary>
        public static BallForces ComputeForces(in BallState s, float time, BallParams p, PhysicsEnvironment env)
        {
            BallForces forces;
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
                // Lift coefficient from the spin ratio S = rω/|v| (fit to wind-tunnel data for footballs).
                float spinRatio = p.Radius * omega / speed;
                float cl = p.MagnusScale / (2f + 1f / spinRatio);
                Vector3 dir = VectorUtil.SafeNormalize(Vector3.Cross(s.AngularVelocity, vRel));
                forces.Magnus = 0.5f * rho * cl * area * speed * speed * dir;
            }
            return forces;
        }

        /// <summary>Free flight (no contacts) for one step. Shared by the simulator, the predictor and solvers.</summary>
        public static void StepState(ref BallState s, float dt, float time, BallParams p, PhysicsEnvironment env,
                                     out BallForces forces)
        {
            forces = ComputeForces(s, time, p, env);
            // semi-implicit Euler
            s.Velocity += forces.Total / p.Mass * dt;
            s.Position += s.Velocity * dt;
            s.AngularVelocity *= MathF.Exp(-p.SpinDecay * dt);
        }

        void ResolveGround(float dt)
        {
            var p = Params;
            float pen = GroundHeight + p.Radius - State.Position.Y;
            if (pen < 0f) { OnGround = false; Rolling = false; return; }

            var n = Vector3.UnitY;
            State.Position.Y = GroundHeight + p.Radius;
            float vn = Vector3.Dot(State.Velocity, n);
            float g = MathF.Abs(Environment.Gravity.Y);

            if (vn < -p.BounceThreshold)
            {
                // Bounce: normal restitution + friction impulse at the contact point (couples spin and slide).
                float jn = -(1f + p.GroundRestitution) * vn * p.Mass;
                State.Velocity += n * (jn / p.Mass);
                ApplyContactFriction(n, p.GroundFriction * jn, Vector3.Zero);
                Bounced?.Invoke(State.Position - n * p.Radius, n, -vn);
                OnGround = false;
                Rolling = false;
                return;
            }

            // Resting contact: the normal force cancels the inward velocity.
            OnGround = true;
            if (vn < 0f) State.Velocity -= n * vn;

            // Kinetic friction over this step (normal impulse ≈ m·g·dt) while the contact point slips. A ball that
            // already rolls is left alone (the air spin decay of StepState must not brake it through friction).
            Rolling = ContactSlip(n) < RollingSlip;
            if (!Rolling)
            {
                ApplyContactFriction(n, p.GroundFriction * p.Mass * g * dt, Vector3.Zero);
                Rolling = ContactSlip(n) < RollingSlip;
            }

            float spinN = Vector3.Dot(State.AngularVelocity, n) * MathF.Exp(-p.GroundSpinDamping * dt);
            if (Rolling)
            {
                // Rolling resistance on the tangential velocity, then lock spin to roll without slipping: ω_t = n × v / r.
                Vector3 vt = State.Velocity - n * Vector3.Dot(State.Velocity, n);
                float speed = vt.Length();
                float decel = p.RollingResistance * g * dt;
                vt = speed > decel ? vt * (1f - decel / speed) : Vector3.Zero;
                State.Velocity = vt + n * Vector3.Dot(State.Velocity, n);
                State.AngularVelocity = Vector3.Cross(n, vt) / p.Radius + n * spinN;
            }
            else
            {
                Vector3 w = State.AngularVelocity;
                State.AngularVelocity = w - n * Vector3.Dot(w, n) + n * spinN;
            }
        }

        float ContactSlip(Vector3 n)
        {
            Vector3 vContact = State.Velocity + Vector3.Cross(State.AngularVelocity, -n * Params.Radius);
            return (vContact - n * Vector3.Dot(vContact, n)).Length();
        }

        /// <summary>Coulomb friction impulse (capped at <paramref name="maxImpulse"/>) at the contact point −n·r, using
        /// the slip velocity relative to a surface moving at <paramref name="surfaceVelocity"/>.</summary>
        void ApplyContactFriction(Vector3 n, float maxImpulse, Vector3 surfaceVelocity)
        {
            if (maxImpulse <= 0f) return;
            var p = Params;
            Vector3 r = -n * p.Radius;
            Vector3 vContact = State.Velocity + Vector3.Cross(State.AngularVelocity, r) - surfaceVelocity;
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

        void ResolveObstacles(Vector3 from)
        {
            if (Obstacles.Count == 0) return;
            float radius = Params.Radius;

            // Swept test: sample the segment travelled this step at ≤ r/4 spacing, stop at the first penetration.
            Vector3 to = State.Position;
            float travelled = Vector3.Distance(from, to);
            int samples = System.Math.Clamp((int)MathF.Ceiling(travelled / (0.25f * radius)), 1, 64);
            for (int k = 1; k <= samples; k++)
            {
                Vector3 pos = k == samples ? to : Vector3.Lerp(from, to, k / (float)samples);
                bool hit = false;
                for (int i = 0; i < Obstacles.Count && !hit; i++)
                    hit = Obstacles[i].Intersect(pos, radius, out _, out _);
                if (!hit) continue;
                State.Position = pos;
                break;
            }

            // Two passes so a ball wedged in the post/crossbar corner settles against both.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < Obstacles.Count; i++)
                {
                    var shape = Obstacles[i];
                    if (!shape.Intersect(State.Position, radius, out var n, out var depth)) continue;
                    State.Position += n * depth;
                    Vector3 contact = State.Position - n * radius;
                    Vector3 surface = shape.SurfaceVelocity(contact);
                    float vn = Vector3.Dot(State.Velocity - surface, n);
                    if (vn >= 0f) continue;
                    float jn = -(1f + Params.FrameRestitution) * vn * Params.Mass;
                    State.Velocity += n * (jn / Params.Mass);
                    ApplyContactFriction(n, shape.Friction * jn, surface);
                    Bounced?.Invoke(contact, n, -vn);
                }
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
            if (VectorUtil.IsFinite(State.Position)) _lastFinitePosition = State.Position;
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
            // The replay recorder may hand back a linear blend of two frames: renormalize so the orientation stays a
            // valid rotation. A blend that cancels out (opposite-sign frames) keeps the previous orientation.
            var q = new Quaternion(d[9], d[10], d[11], d[12]);
            float len = q.Length();
            if (len > 1e-4f && float.IsFinite(len)) State.Orientation = q * (1f / len);
            else if (State.Orientation.LengthSquared() < 1e-8f) State.Orientation = Quaternion.Identity;
            PreviousState = State;
            SyncShape();
        }
    }
}
