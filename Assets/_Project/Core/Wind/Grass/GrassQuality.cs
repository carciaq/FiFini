using Fifini.Core.Settings;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// Per-quality budget of the shell grass (Rendering/Grass/GrassShell.shader over <see cref="GrassLayout"/>):
    /// number of layers, strand density and how far from the camera the strands fade into the pitch ground.
    /// No per-blade simulation, no compute shaders, no trample map.
    /// </summary>
    public sealed class GrassQualityProfile
    {
        /// <summary>Number of shell layers (each layer is one more pass of the grass area's pixels).</summary>
        public int ShellCount = 8;

        /// <summary>Strands per metre in the shell pattern (density = StrandsPerMetre² per m²).</summary>
        public float StrandsPerMetre = 40f;

        /// <summary>Camera distance (m) at which the strands have faded out (only the ground is left).</summary>
        public float ShellFadeDistance = 70f;

        /// <summary>Grid cell size of the shell mesh, m (wind is sampled per vertex).</summary>
        public float CellSize = 2f;

        /// <summary>The game preset (<see cref="SimQuality.High"/>).</summary>
        public static GrassQualityProfile High() => new GrassQualityProfile();

        /// <summary>Cheaper still: fewer layers, coarser strands, shorter fade.</summary>
        public static GrassQualityProfile Low() => new GrassQualityProfile
        {
            ShellCount = 5,
            StrandsPerMetre = 30f,
            ShellFadeDistance = 45f,
            CellSize = 2f,
        };

        public static GrassQualityProfile For(SimQuality level) => level == SimQuality.Low ? Low() : High();

        /// <summary>Layer count the renderer uses (1..16).</summary>
        public int ValidShellCount => System.Math.Clamp(ShellCount, 1, 16);

        /// <summary>Strands per m² (shown in the perf HUD / benchmark as the grass density).</summary>
        public float StrandsPerSquareMetre => StrandsPerMetre * StrandsPerMetre;
    }
}
