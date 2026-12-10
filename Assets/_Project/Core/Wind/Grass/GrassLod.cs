using System;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// Shell grass layers and their distance fade. Reference implementation of <c>FifiniGrassShellFade</c> in
    /// Rendering/Grass/GrassCommon.hlsl (keep both in sync; WindGrassHlslSyncTests checks the constant).
    /// Layer k of n sits at height h = (k + 1) / n of the grass height; strands shorter than h are cut away in that
    /// layer. Far from the camera the strands shrink to nothing, leaving only the pitch ground.
    /// </summary>
    public static class GrassLod
    {
        /// <summary>Fraction of the fade distance where the shells start to fade out.</summary>
        public const float FadeStartFraction = 0.6f;

        /// <summary>Height (0..1] of layer <paramref name="layer"/> of <paramref name="count"/>.</summary>
        public static float LayerHeight(int layer, int count)
        {
            count = System.Math.Max(1, count);
            layer = System.Math.Max(0, System.Math.Min(count - 1, layer));
            return (layer + 1f) / count;
        }

        /// <summary>Strand height multiplier at a camera distance: 1 near, smoothly 0 at <paramref name="fadeDistance"/>.</summary>
        public static float DistanceFade(float distance, float fadeDistance)
        {
            if (!(fadeDistance > 0f) || distance >= fadeDistance) return 0f;
            float start = fadeDistance * FadeStartFraction;
            if (distance <= start) return 1f;
            float t = (distance - start) / (fadeDistance - start);
            return 1f - t * t * (3f - 2f * t);
        }
    }
}
