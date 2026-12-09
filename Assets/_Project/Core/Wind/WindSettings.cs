namespace Fifini.Core.Wind
{
    /// <summary>User-facing wind parameters. Mirrored into a GPU constant buffer for the grass.</summary>
    public sealed class WindSettings
    {
        /// <summary>Mean wind speed, m/s.</summary>
        public float Speed = 4f;

        /// <summary>Heading the wind blows TOWARD, degrees. 0° = +Z (into the pitch), 90° = +X.</summary>
        public float DirectionDegrees = 70f;

        /// <summary>0 = steady breeze, 1 = stormy squall. Scales the noise amplitude.</summary>
        public float Turbulence = 0.5f;

        /// <summary>Spatial frequency of gusts, 1/m. Smaller = bigger gust fronts.</summary>
        public float NoiseScale = 0.08f;

        /// <summary>How fast gust patterns travel downwind, as a fraction of <see cref="Speed"/>.</summary>
        public float GustAdvection = 0.8f;

        /// <summary>How fast the noise pattern itself evolves, 1/s.</summary>
        public float Evolution = 0.35f;

        /// <summary>Max sideways deviation of the local direction, degrees, at Turbulence = 1.</summary>
        public float DirectionJitterDegrees = 35f;

        public WindSettings Clone() => (WindSettings)MemberwiseClone();
    }
}
