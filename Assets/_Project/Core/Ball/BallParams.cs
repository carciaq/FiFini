namespace Fifini.Core.Ball
{
    /// <summary>Physical properties of a size-5 football. Defaults follow regulation values.</summary>
    public sealed class BallParams
    {
        /// <summary>kg (regulation 0.41–0.45).</summary>
        public float Mass = 0.43f;

        /// <summary>m (circumference 0.68–0.70 m → r ≈ 0.11).</summary>
        public float Radius = 0.11f;

        /// <summary>Drag coefficient C_d (≈0.25 at typical kick speeds, post drag crisis).</summary>
        public float DragCoefficient = 0.25f;

        /// <summary>Scales the Magnus lift. 1 = physical estimate C_L = 1 / (2 + 1/S), S = rω/|v|.</summary>
        public float MagnusScale = 1f;

        /// <summary>Spin decay rate in air, 1/s.</summary>
        public float SpinDecay = 0.06f;

        /// <summary>Coefficient of restitution against grass.</summary>
        public float GroundRestitution = 0.62f;

        /// <summary>Coefficient of restitution against goal frame.</summary>
        public float FrameRestitution = 0.75f;

        /// <summary>Sliding friction against grass.</summary>
        public float GroundFriction = 0.45f;

        /// <summary>Rolling resistance coefficient on grass (deceleration = c · g).</summary>
        public float RollingResistance = 0.06f;

        /// <summary>Normal speed (m/s) below which a ground contact stops bouncing and becomes rolling/sliding.</summary>
        public float BounceThreshold = 0.5f;

        /// <summary>Decay rate (1/s) of the spin about the vertical axis while the ball is on the grass.</summary>
        public float GroundSpinDamping = 1.5f;

        public float CrossSectionArea => System.MathF.PI * Radius * Radius;

        /// <summary>Moment of inertia of a thin spherical shell: 2/3 m r².</summary>
        public float Inertia => 2f / 3f * Mass * Radius * Radius;

        public BallParams Clone() => (BallParams)MemberwiseClone();
    }
}
