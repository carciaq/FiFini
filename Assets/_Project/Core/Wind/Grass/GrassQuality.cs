using Fifini.Core.Settings;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// Per-quality budget of the GPU grass. <see cref="SimSettings.GrassDensity"/> (blades/m² near the camera) is
    /// multiplied by <see cref="DensityScale"/>; the distances define the LOD bands
    /// (blades → shell layer → B4's ground).
    /// </summary>
    public sealed class GrassQualityProfile
    {
        /// <summary>Multiplier on <see cref="SimSettings.GrassDensity"/>.</summary>
        public float DensityScale = 1f;

        /// <summary>Full blade density up to this camera distance, m.</summary>
        public float BladeNearDistance = 12f;

        /// <summary>No individual blades beyond this camera distance, m.</summary>
        public float BladeFarDistance = 35f;

        /// <summary>Segments per blade (3 or 4).</summary>
        public int BladeSegments = 4;

        /// <summary>Number of shell layers drawn at mid distance.</summary>
        public int ShellCount = 10;

        /// <summary>Shells start to fade in at this camera distance, m.</summary>
        public float ShellStartDistance = 6f;

        /// <summary>Shells are fully faded out (only the ground is left) at this camera distance, m.</summary>
        public float ShellEndDistance = 90f;

        /// <summary>Upper bound of blade instances in the GPU buffer.</summary>
        public int MaxBlades = 600000;

        /// <summary>Trample map resolution along X (Z follows the area's aspect ratio).</summary>
        public int TrampleResolution = 1024;

        public static GrassQualityProfile High() => new GrassQualityProfile();

        public static GrassQualityProfile Low() => new GrassQualityProfile
        {
            DensityScale = 0.45f,
            BladeNearDistance = 7f,
            BladeFarDistance = 20f,
            BladeSegments = 3,
            ShellCount = 5,
            ShellStartDistance = 4f,
            ShellEndDistance = 60f,
            MaxBlades = 160000,
            TrampleResolution = 512,
        };

        public static GrassQualityProfile For(QualityLevel level) => level == QualityLevel.Low ? Low() : High();

        /// <summary>Effective blades per m² near the camera for a given <see cref="SimSettings.GrassDensity"/>.</summary>
        public float EffectiveDensity(float grassDensity) => System.Math.Max(0f, grassDensity) * DensityScale;

        /// <summary>Vertices drawn per blade instance (triangle list of a strip with
        /// 2·segments+1 vertices: 2·segments−1 triangles).</summary>
        public int VerticesPerBlade => GrassLod.VerticesPerBlade(BladeSegments);
    }
}
