using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;

namespace Fifini.Core.Cloth
{
    /// <summary>
    /// Two-way coupling between a cloth (the goal net) and the ball.
    ///
    /// The cloth treats the ball as a moving sphere collider (<see cref="BallSimulator.Shape"/>) and pushes its
    /// particles out of it; every push is reported through <see cref="ClothSystem.Contact"/> as a momentum transfer
    /// <c>m·Δv</c>. At the end of each cloth step the opposite impulse is applied to the ball with
    /// <see cref="BallSimulator.ApplyImpulse"/> (momentum conservation). A slack net therefore barely slows the
    /// ball, while a taut net — whose particles are held back by springs and pins — stops it.
    ///
    /// <see cref="ClothSettings.ImpactAbsorption"/> (0..1) is the fraction of the ball's incoming normal speed the
    /// net dissipates: after the impulse, the ball may rebound out of the net with at most
    /// <c>(1 − ImpactAbsorption) × incoming normal speed</c>. Sliding along the net is opposed by Coulomb friction
    /// (<see cref="Friction"/> × normal impulse), and each contact step removes <c>ImpactAbsorption</c> of the ball's spin.
    /// </summary>
    public sealed class ClothBallCoupling : IDisposable
    {
        public ClothBallCoupling(ClothSystem cloth, BallSimulator ball)
        {
            Cloth = cloth ?? throw new ArgumentNullException(nameof(cloth));
            Ball = ball ?? throw new ArgumentNullException(nameof(ball));
            if (!Cloth.Colliders.Contains(Ball.Shape)) Cloth.Colliders.Add(Ball.Shape);
            Cloth.Contact += OnContact;
            Cloth.Stepped += OnStepped;
            Cloth.SleepChanged += OnSleepChanged;
        }

        public ClothSystem Cloth { get; }
        public BallSimulator Ball { get; }
        public bool Enabled { get; set; } = true;

        /// <summary>Coulomb friction coefficient between the mesh and the ball (a net grips strongly).</summary>
        public float Friction { get; set; } = 1.0f;

        /// <summary>Impulse applied to the ball in the last step, N·s.</summary>
        public Vector3 LastImpulse { get; private set; }

        /// <summary>Number of particles touching the ball in the last step.</summary>
        public int LastContactCount { get; private set; }

        /// <summary>True if the ball touched the cloth in the last step.</summary>
        public bool InContact => LastContactCount > 0;

        public event Action<Vector3> ImpulseApplied;

        void OnContact(int particle, ICollisionShape shape, Vector3 normal, float normalSpeed)
        {
            if (!Enabled || !ReferenceEquals(shape, Ball.Shape)) return;
            if (Cloth.IsPinned(particle))
            {
                // Rigid contact (pegs, frame): the ball must lose its velocity toward that point.
                _rigidNormal += normal;
                _contacts++;
                return;
            }
            float m = Cloth.ParticleMass(particle);
            if (!(m > 0f) || !float.IsFinite(normalSpeed)) return;
            _impulse -= normal * (m * normalSpeed);
            _contacts++;
        }

        void OnStepped(float dt)
        {
            LastContactCount = _contacts;
            Vector3 j = _impulse;
            Vector3 rigid = _rigidNormal;
            _impulse = Vector3.Zero;
            _rigidNormal = Vector3.Zero;
            _contacts = 0;
            LastImpulse = Vector3.Zero;
            if (!Enabled || LastContactCount == 0) return;

            float mass = Ball.Params.Mass;
            Vector3 v = Ball.State.Velocity;
            float rigidLen = rigid.Length();
            if (rigidLen > 1e-9f)
            {
                // Contact normal points from the ball to the pinned particles: cancel the approach velocity.
                Vector3 rn = rigid / rigidLen;
                float approach = Vector3.Dot(v + j / mass, rn);
                if (approach > 0f) j -= rn * (approach * mass);
            }
            float jLen = j.Length();
            float absorption = System.Math.Clamp(Cloth.Settings.ImpactAbsorption, 0f, 1f);

            if (jLen > 1e-9f && float.IsFinite(jLen))
            {
                Vector3 n = j / jLen;                 // direction the net pushes the ball
                float vnBefore = Vector3.Dot(v, n);   // < 0: ball moving into the net
                float vnAfter = vnBefore + jLen / mass;
                float maxOut = MathF.Max(0f, -vnBefore) * (1f - absorption);
                if (vnAfter > maxOut)
                {
                    float allowed = MathF.Max(0f, maxOut - vnBefore) * mass;
                    j = n * allowed;
                }

                // Friction (Coulomb): the mesh grips the ball, removing sliding velocity along the net up to
                // Friction × normal impulse. Without it a ball hitting the slanted back panel slides up and out.
                Vector3 vAfter = v + j / mass;
                Vector3 vt = vAfter - n * Vector3.Dot(vAfter, n);
                float vtLen = vt.Length();
                if (vtLen > 1e-6f)
                {
                    float jn = MathF.Max(0f, Vector3.Dot(j, n));
                    float jt = MathF.Min(vtLen * mass, MathF.Max(0f, Friction) * jn);
                    j -= vt * (jt / vtLen);
                }
            }

            if (!float.IsFinite(j.X) || !float.IsFinite(j.Y) || !float.IsFinite(j.Z)) return;
            Ball.ApplyImpulse(j);
            // The mesh also grips the ball's surface: remove the same fraction of its spin as of its normal speed, so
            // a rolling ball stopped by the net cannot drive itself on (spin–slip friction on the grass) under the net.
            if (jLen > 1e-9f) Ball.State.AngularVelocity *= 1f - absorption;
            LastImpulse = j;
            ImpulseApplied?.Invoke(j);
        }

        // A sleeping cloth raises no Stepped events: clear the last step's contact state so InContact does not stick.
        void OnSleepChanged(bool asleep)
        {
            if (!asleep) return;
            _impulse = Vector3.Zero;
            _rigidNormal = Vector3.Zero;
            _contacts = 0;
            LastContactCount = 0;
            LastImpulse = Vector3.Zero;
        }

        public void Dispose()
        {
            Cloth.Contact -= OnContact;
            Cloth.Stepped -= OnStepped;
            Cloth.SleepChanged -= OnSleepChanged;
            Cloth.Colliders.Remove(Ball.Shape);
        }

        Vector3 _impulse;
        Vector3 _rigidNormal;
        int _contacts;
    }
}
