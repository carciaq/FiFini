using System;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// Distance LOD of the blades. Reference implementation of <c>FifiniGrassDensityFactor</c> in
    /// Rendering/Grass/GrassCommon.hlsl (keep both in sync; WindGrassHlslSyncTests checks the constants).
    /// Blade i of a chunk (of N candidates) is kept when (i + 0.5) / N &lt; DensityFactor(distance), so blades
    /// never pop in a different order as the camera moves, and thinned-out blades get wider to keep coverage.
    /// </summary>
    public static class GrassLod
    {
        /// <summary>Fraction of the far band over which the density fades to zero.</summary>
        public const float FarFadeFraction = 0.25f;

        /// <summary>Maximum width multiplier applied to thinned-out blades.</summary>
        public const float MaxWidthCompensation = 2.5f;

        /// <summary>1 inside <paramref name="near"/>, ~(near/d)² beyond, smoothly 0 at <paramref name="far"/>.</summary>
        public static float DensityFactor(float distance, float near, float far)
        {
            if (far <= 0f || distance >= far) return 0f;
            near = MathF.Max(1e-3f, MathF.Min(near, far));
            float f = distance <= near ? 1f : (near / distance) * (near / distance);
            float fadeStart = far * (1f - FarFadeFraction);
            float t = Saturate((distance - fadeStart) / (far - fadeStart));
            return f * (1f - t * t * (3f - 2f * t));
        }

        /// <summary>Width multiplier for a blade kept with probability <paramref name="densityFactor"/>.</summary>
        public static float WidthCompensation(float densityFactor)
        {
            if (densityFactor <= 0f) return MaxWidthCompensation;
            return MathF.Min(MaxWidthCompensation, 1f / MathF.Sqrt(MathF.Min(1f, densityFactor)));
        }

        /// <summary>Is the blade with index <paramref name="index"/> out of <paramref name="candidates"/> drawn?</summary>
        public static bool Keep(int index, int candidates, float densityFactor) =>
            candidates > 0 && (index + 0.5f) / candidates < densityFactor;

        /// <summary>Grow-in factor (0..1) applied to the height of a kept blade near its LOD threshold.</summary>
        public static float GrowIn(int index, int candidates, float densityFactor)
        {
            if (candidates <= 0) return 0f;
            float r = (index + 0.5f) / candidates;
            return Saturate((densityFactor - r) / (0.15f * MathF.Max(densityFactor, 1e-3f)));
        }

        public static int VerticesPerBlade(int segments)
        {
            segments = System.Math.Max(1, segments);
            return 3 * (2 * segments - 1);
        }

        /// <summary>Candidate blades in a square chunk of <paramref name="chunkSize"/> metres.</summary>
        public static int CandidatesPerChunk(float effectiveDensity, float chunkSize) =>
            (int)MathF.Ceiling(MathF.Max(0f, effectiveDensity) * chunkSize * chunkSize);

        static float Saturate(float x) => x < 0f ? 0f : (x > 1f ? 1f : x);
    }
}
