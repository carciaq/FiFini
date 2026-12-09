using System;
using Fifini.Core.Grass;

namespace Fifini.Core.Settings
{
    /// <summary>
    /// Everything that <see cref="SimSettings.Quality"/> (Low / High) changes, in one table, so the runtime switch,
    /// the editor step that writes the Low URP asset and the tests all read the same numbers.
    /// <list type="bullet">
    /// <item>Grass: <see cref="Grass"/> (B3's <see cref="GrassQualityProfile"/>: density, LOD distances, shells).</item>
    /// <item>Cloth: solver iterations (flag, net, shirt) and grid resolution (flag particles, net cell size).</item>
    /// <item>Rendering: shadows, SSAO, MSAA, render scale, post-processing extras.</item>
    /// </list>
    /// The cloth presets in <see cref="SimSettings"/> keep the user's values; the preset only scales what the solver
    /// uses, so switching back to High gives the user's values back. Owned by Stage D (integration).
    /// </summary>
    public sealed class SimQualityPreset
    {
        public SimQuality Level = SimQuality.High;

        // ---------- grass ----------
        public GrassQualityProfile Grass = GrassQualityProfile.High();

        // ---------- cloth ----------
        /// <summary>Multiplier on <c>ClothSettings.Iterations</c> of the flag and the net.</summary>
        public float ClothIterationScale = 1f;

        /// <summary>Multiplier on the shirt's iterations (the shirt is small and close to the camera).</summary>
        public float ShirtIterationScale = 1f;

        /// <summary>Multiplier on the flag's particle count per side.</summary>
        public float FlagResolutionScale = 1f;

        /// <summary>Multiplier on the net's cell size (larger = fewer particles).</summary>
        public float NetCellSizeScale = 1f;

        // ---------- rendering (URP) ----------
        /// <summary>Main-light shadow distance, m.</summary>
        public float ShadowDistance = 160f;

        /// <summary>Shadow cascades (1, 2 or 4).</summary>
        public int ShadowCascades = 4;

        /// <summary>Main-light shadow map size, texels.</summary>
        public int ShadowResolution = 4096;

        public bool SoftShadows = true;

        /// <summary>URP soft shadow quality: 1 = Low, 2 = Medium, 3 = High.</summary>
        public int SoftShadowQuality = 3;

        public bool Ssao = true;

        /// <summary>MSAA sample count: 1 (off), 2, 4 or 8.</summary>
        public int Msaa = 4;

        /// <summary>URP render scale (1 = native resolution).</summary>
        public float RenderScale = 1f;

        /// <summary>Per-object additional (flood)light limit.</summary>
        public int AdditionalLightsPerObject = 8;

        /// <summary>Bloom (floodlight glow).</summary>
        public bool Bloom = true;

        /// <summary>Cheap grading extras: vignette, white balance, shadows/midtones/highlights.</summary>
        public bool PostExtras = true;

        public static SimQualityPreset High() => new SimQualityPreset();

        public static SimQualityPreset Low() => new SimQualityPreset
        {
            Level = SimQuality.Low,
            Grass = GrassQualityProfile.Low(),
            ClothIterationScale = 0.6f,
            ShirtIterationScale = 0.75f,
            FlagResolutionScale = 0.75f,
            NetCellSizeScale = 1.4f,
            ShadowDistance = 80f,
            ShadowCascades = 2,
            ShadowResolution = 2048,
            SoftShadows = true,
            SoftShadowQuality = 1,
            Ssao = false,
            Msaa = 1,
            RenderScale = 1f,
            AdditionalLightsPerObject = 4,
            Bloom = true,
            PostExtras = false,
        };

        public static SimQualityPreset For(SimQuality level) => level == SimQuality.Low ? Low() : High();

        // Cached instances for per-frame readers (don't mutate them).
        static readonly SimQualityPreset CachedHigh = High();
        static readonly SimQualityPreset CachedLow = Low();

        /// <summary>Shared read-only instance for code that asks every frame (no allocation).</summary>
        public static SimQualityPreset Shared(SimQuality level) => level == SimQuality.Low ? CachedLow : CachedHigh;

        // ---------- helpers ----------

        /// <summary>Flag particles per side after scaling (2..40, the range of CornerFlagCloth).</summary>
        public int ScaledFlagResolution(int resolution) =>
            System.Math.Clamp((int)MathF.Round(System.Math.Max(2, resolution) * Safe(FlagResolutionScale)), 2, 40);

        /// <summary>Net cell size after scaling, m (0.12..0.6, the range of GoalNetCloth).</summary>
        public float ScaledNetCellSize(float cellSize)
        {
            float c = float.IsFinite(cellSize) && cellSize > 0f ? cellSize : 0.25f;
            return System.Math.Clamp(c * Safe(NetCellSizeScale), 0.12f, 0.6f);
        }

        /// <summary>Solver iterations after scaling (1..64, the clamp of ClothSystem).</summary>
        public static int ScaledIterations(int iterations, float scale) =>
            System.Math.Clamp((int)MathF.Round(System.Math.Max(1, iterations) * Safe(scale)), 1, 64);

        /// <summary>MSAA sample count rounded down to one URP accepts (1, 2, 4, 8).</summary>
        public int ValidMsaa => Msaa >= 8 ? 8 : Msaa >= 4 ? 4 : Msaa >= 2 ? 2 : 1;

        /// <summary>Shadow cascade count URP accepts (1..4).</summary>
        public int ValidCascades => System.Math.Clamp(ShadowCascades, 1, 4);

        static float Safe(float scale) => float.IsFinite(scale) && scale > 0f ? scale : 1f;
    }
}
