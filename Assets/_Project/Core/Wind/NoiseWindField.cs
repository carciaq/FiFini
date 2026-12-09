using System;
using System.Numerics;
using Fifini.Core.Math;

namespace Fifini.Core.Wind
{
    /// <summary>
    /// Reference wind field:
    ///   f(x, t) = R(jitter · n2(x', t)) · d · speed · max(0, 1 + turbulence · n1(x', t)) + vertical eddies
    /// where x' = x·scale − d·speed·advection·t·scale is the position advected downwind (gusts travel with the
    /// wind), n1 and n2 are fBm noise. Ported 1:1 to HLSL for the grass.
    /// </summary>
    public sealed class NoiseWindField : IWindField
    {
        public NoiseWindField(WindSettings settings) { Settings = settings ?? new WindSettings(); }

        public WindSettings Settings { get; set; }

        public Vector3 Sample(Vector3 position, float time)
        {
            var s = Settings;
            if (s.Speed <= 0f) return Vector3.Zero;

            Vector3 dir = VectorUtil.HeadingToDirection(s.DirectionDegrees);
            Vector3 advected = (position - dir * (s.Speed * s.GustAdvection * time)) * s.NoiseScale;
            float tEvo = time * s.Evolution;

            float gust = Noise.Fbm(new Vector3(advected.X, advected.Y + tEvo, advected.Z), 3);
            float swirl = Noise.Fbm(new Vector3(advected.Z + 31.7f, advected.Y - tEvo, advected.X + 17.3f), 2);
            float lift = Noise.Gradient(advected.X * 2f + 5.1f, tEvo * 1.7f, advected.Z * 2f - 9.4f);

            float magnitude = s.Speed * MathF.Max(0f, 1f + s.Turbulence * 1.6f * gust);
            float angle = swirl * s.Turbulence * s.DirectionJitterDegrees * (MathF.PI / 180f);
            float c = MathF.Cos(angle), sn = MathF.Sin(angle);
            var local = new Vector3(dir.X * c + dir.Z * sn, 0f, -dir.X * sn + dir.Z * c);

            return local * magnitude + new Vector3(0f, lift * s.Turbulence * 0.25f * s.Speed, 0f);
        }
    }
}
