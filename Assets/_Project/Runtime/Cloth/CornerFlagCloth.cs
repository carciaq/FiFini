using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.Cloth
{
    /// <summary>
    /// Corner flag: the transform is the base of the pole; the flag is pinned along the top of the pole and the pole
    /// is a capsule collider so the flag wraps around it when the wind turns. Reads <c>SimSettings.Flag</c>.
    /// </summary>
    public sealed class CornerFlagCloth : ClothComponent
    {
        [Header("Pole")]
        [SerializeField] float poleHeight = PitchGeometry.CornerFlagHeight;
        [SerializeField] float poleRadius = 0.02f;

        [Header("Flag")]
        [SerializeField] float width = 0.5f;
        [SerializeField] float height = 0.4f;
        [SerializeField] [Range(2, 40)] int resolutionX = 12;
        [SerializeField] [Range(2, 40)] int resolutionY = 10;
        [Tooltip("Initial direction of the flag (local XZ).")]
        [SerializeField] Vector3 restDirection = new Vector3(-1f, 0f, 1f);

        public float PoleHeight => poleHeight;
        public float PoleRadius => poleRadius;
        public float Width => width;
        public float Height => height;

        public void Configure(float poleHeightMetres, float poleRadiusMetres, float flagWidth, float flagHeight,
                              int particlesX, int particlesY, Vector3 initialDirection)
        {
            poleHeight = poleHeightMetres;
            poleRadius = poleRadiusMetres;
            width = flagWidth;
            height = flagHeight;
            resolutionX = Mathf.Clamp(particlesX, 2, 40);
            resolutionY = Mathf.Clamp(particlesY, 2, 40);
            restDirection = initialDirection;
            if (isActiveAndEnabled) Rebuild();
        }

        void Reset()
        {
            preset = ClothPresetSlot.Flag;
            replayId = "corner-flag";
        }

        protected override ClothSystem CreateCloth(ClothSettings settings, PhysicsEnvironment environment)
        {
            // Stage D: particle count per side follows the quality preset (Low = 75 %).
            return ClothLayouts.CreateCornerFlag(replayId, System.Numerics.Vector3.Zero, poleHeight, poleRadius,
                                                 width, height, Quality.ScaledFlagResolution(resolutionX),
                                                 Quality.ScaledFlagResolution(resolutionY), restDirection.ToNumerics(),
                                                 settings, environment);
        }

        /// <summary>
        /// A light flag never comes fully to rest (it keeps twitching a few cm/s even in calm air), so it may sleep below
        /// 8 cm/s, but only while the wind at the flag is below 0.75 m/s; it wakes when the wind changes by 0.5 m/s.
        /// In any visible wind it keeps waving.
        /// </summary>
        protected override void ConfigureSleep(ClothSystem cloth)
        {
            cloth.SleepSpeedThreshold = 0.08f;
            cloth.SleepMaxWindSpeed = 0.75f;
        }

        protected override void BeforeStep(float dt, float time)
        {
            // Keep the pole collider on the transform (the pole may be moved in the editor or by a set piece).
            if (Cloth.Colliders.Count > 0 && Cloth.Colliders[0] is CapsuleShape pole)
            {
                pole.A = transform.position.ToNumerics();
                pole.B = transform.TransformPoint(new Vector3(0f, poleHeight, 0f)).ToNumerics();
                pole.Radius = poleRadius;
            }
        }
    }
}
