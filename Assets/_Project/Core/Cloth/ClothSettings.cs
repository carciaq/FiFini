namespace Fifini.Core.Cloth
{
    /// <summary>Material parameters of a cloth. Stiffness values are normalized 0..1 per solver iteration set.</summary>
    public sealed class ClothSettings
    {
        public string Name = "Default";

        /// <summary>Areal density, kg/m² (nylon flag ≈ 0.07, cotton shirt ≈ 0.15, wet shirt ≈ 0.45).</summary>
        public float Density = 0.15f;

        /// <summary>Resistance to stretching along the weave (structural springs), 0..1.</summary>
        public float StructuralStiffness = 0.95f;

        /// <summary>Resistance to shearing (diagonal springs), 0..1.</summary>
        public float ShearStiffness = 0.6f;

        /// <summary>Resistance to folding (springs skipping one particle), 0..1. Low = wrinkles easily.</summary>
        public float BendStiffness = 0.2f;

        /// <summary>Velocity damping per second (energy loss), 0..~5.</summary>
        public float Damping = 0.4f;

        /// <summary>Constraint solver iterations per step. More = stiffer and more expensive.</summary>
        public int Iterations = 8;

        /// <summary>Aerodynamic drag coefficient on the cloth's normal direction.</summary>
        public float DragCoefficient = 1.1f;

        /// <summary>Aerodynamic lift coefficient (tangential flutter).</summary>
        public float LiftCoefficient = 0.25f;

        /// <summary>Collision thickness of each particle, m.</summary>
        public float ParticleRadius = 0.01f;

        /// <summary>Fraction of the ball's momentum absorbed per contact (nets are very absorbent).</summary>
        public float ImpactAbsorption = 0.5f;

        /// <summary>
        /// Long-range attachments: a free particle may not get farther from its nearest pinned particle than its rest
        /// distance along the cloth × (1 + TetherSlack). Stops the "rubber" over-stretch of iterative solvers on big
        /// cloths (net) at almost no cost. Negative = disabled.
        /// </summary>
        public float TetherSlack = 0.1f;

        public ClothSettings Clone() => (ClothSettings)MemberwiseClone();
    }

    public static class ClothPresets
    {
        public static ClothSettings NylonFlag() => new ClothSettings
        {
            Name = "Nylon flag", Density = 0.07f, StructuralStiffness = 0.98f, ShearStiffness = 0.3f,
            BendStiffness = 0.15f, Damping = 0.25f, Iterations = 8, DragCoefficient = 1.2f, LiftCoefficient = 0.35f,
            ParticleRadius = 0.005f,
        };

        public static ClothSettings GoalNet() => new ClothSettings
        {
            Name = "Goal net", Density = 0.25f, StructuralStiffness = 0.85f, ShearStiffness = 0.2f,
            BendStiffness = 0f, Damping = 0.8f, Iterations = 10, DragCoefficient = 0.25f, LiftCoefficient = 0.05f,
            ParticleRadius = 0.02f, ImpactAbsorption = 0.85f, TetherSlack = 0.1f,
        };

        public static ClothSettings CottonShirt() => new ClothSettings
        {
            Name = "Cotton shirt", Density = 0.15f, StructuralStiffness = 0.95f, ShearStiffness = 0.6f,
            BendStiffness = 0.25f, Damping = 0.5f, Iterations = 12, DragCoefficient = 1.0f, LiftCoefficient = 0.2f,
            ParticleRadius = 0.012f,
        };

        public static ClothSettings WetShirt() => new ClothSettings
        {
            Name = "Wet shirt", Density = 0.45f, StructuralStiffness = 0.97f, ShearStiffness = 0.75f,
            BendStiffness = 0.1f, Damping = 1.4f, Iterations = 12, DragCoefficient = 0.7f, LiftCoefficient = 0.1f,
            ParticleRadius = 0.012f,
        };
    }
}
