using Fifini.Core.Cloth;
using UnityEngine;

namespace Fifini.Runtime.Cloth
{
    /// <summary>
    /// Cloth material preset as an asset (nylon flag, goal net, cotton shirt, wet shirt). Mirrors
    /// <see cref="ClothSettings"/>; a <see cref="ClothComponent"/> copies it into its SimSettings
    /// slot when play mode starts. Create the four defaults with FiFini ▸ Cloth ▸ Create Preset Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "FiFini/Cloth Preset", fileName = "ClothPreset")]
    public sealed class ClothPresetAsset : ScriptableObject
    {
        public string displayName = "Default";
        [Tooltip("Areal density, kg/m².")] [Min(0.001f)] public float density = 0.15f;
        [Range(0f, 1f)] public float structuralStiffness = 0.95f;
        [Range(0f, 1f)] public float shearStiffness = 0.6f;
        [Range(0f, 1f)] public float bendStiffness = 0.2f;
        [Tooltip("Velocity damping per second.")] [Range(0f, 5f)] public float damping = 0.4f;
        [Range(1, 24)] public int iterations = 8;
        [Range(0f, 3f)] public float dragCoefficient = 1.1f;
        [Range(0f, 2f)] public float liftCoefficient = 0.25f;
        [Tooltip("Collision thickness, m.")] [Range(0f, 0.1f)] public float particleRadius = 0.01f;
        [Range(0f, 1f)] public float impactAbsorption = 0.5f;
        [Tooltip("Long-range attachment slack (negative = off).")] [Range(-0.01f, 0.5f)] public float tetherSlack = 0.1f;

        public ClothSettings ToSettings()
        {
            var s = new ClothSettings();
            ApplyTo(s);
            return s;
        }

        public void ApplyTo(ClothSettings s)
        {
            if (s == null) return;
            s.Name = displayName;
            s.Density = density;
            s.StructuralStiffness = structuralStiffness;
            s.ShearStiffness = shearStiffness;
            s.BendStiffness = bendStiffness;
            s.Damping = damping;
            s.Iterations = iterations;
            s.DragCoefficient = dragCoefficient;
            s.LiftCoefficient = liftCoefficient;
            s.ParticleRadius = particleRadius;
            s.ImpactAbsorption = impactAbsorption;
            s.TetherSlack = tetherSlack;
        }

        public void CopyFrom(ClothSettings s)
        {
            if (s == null) return;
            displayName = s.Name;
            density = s.Density;
            structuralStiffness = s.StructuralStiffness;
            shearStiffness = s.ShearStiffness;
            bendStiffness = s.BendStiffness;
            damping = s.Damping;
            iterations = s.Iterations;
            dragCoefficient = s.DragCoefficient;
            liftCoefficient = s.LiftCoefficient;
            particleRadius = s.ParticleRadius;
            impactAbsorption = s.ImpactAbsorption;
            tetherSlack = s.TetherSlack;
        }
    }
}
