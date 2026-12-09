using System;
using System.Numerics;

namespace Fifini.Core.Math
{
    /// <summary>
    /// Deterministic 3D gradient noise built only from integer hashing and float math, so it can be
    /// ported 1:1 to HLSL (see Rendering/Shared/FifiniNoise.hlsl). Do not change one side without the other:
    /// the wind felt by the grass (GPU) and by cloth and ball (CPU) must match.
    /// Output range of <see cref="Gradient"/> is roughly [-1, 1].
    /// </summary>
    public static class Noise
    {
        /// <summary>Integer hash (PCG-style). Same constants as the HLSL port.</summary>
        public static uint Hash(uint x)
        {
            x = x * 747796405u + 2891336453u;
            uint word = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
            return (word >> 22) ^ word;
        }

        public static uint Hash(int x, int y, int z)
        {
            return Hash(unchecked((uint)x) ^ Hash(unchecked((uint)y) ^ Hash(unchecked((uint)z))));
        }

        static float Grad(uint h, float x, float y, float z)
        {
            // 12 edge directions of a cube (Perlin's improved noise gradients)
            switch (h % 12u)
            {
                case 0: return x + y;
                case 1: return -x + y;
                case 2: return x - y;
                case 3: return -x - y;
                case 4: return x + z;
                case 5: return -x + z;
                case 6: return x - z;
                case 7: return -x - z;
                case 8: return y + z;
                case 9: return -y + z;
                case 10: return y - z;
                default: return -y - z;
            }
        }

        static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);
        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>Gradient noise in roughly [-1, 1].</summary>
        public static float Gradient(float x, float y, float z)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
            float fx = x - ix, fy = y - iy, fz = z - iz;
            float u = Fade(fx), v = Fade(fy), w = Fade(fz);

            float n000 = Grad(Hash(ix, iy, iz), fx, fy, fz);
            float n100 = Grad(Hash(ix + 1, iy, iz), fx - 1, fy, fz);
            float n010 = Grad(Hash(ix, iy + 1, iz), fx, fy - 1, fz);
            float n110 = Grad(Hash(ix + 1, iy + 1, iz), fx - 1, fy - 1, fz);
            float n001 = Grad(Hash(ix, iy, iz + 1), fx, fy, fz - 1);
            float n101 = Grad(Hash(ix + 1, iy, iz + 1), fx - 1, fy, fz - 1);
            float n011 = Grad(Hash(ix, iy + 1, iz + 1), fx, fy - 1, fz - 1);
            float n111 = Grad(Hash(ix + 1, iy + 1, iz + 1), fx - 1, fy - 1, fz - 1);

            float x00 = Lerp(n000, n100, u), x10 = Lerp(n010, n110, u);
            float x01 = Lerp(n001, n101, u), x11 = Lerp(n011, n111, u);
            return Lerp(Lerp(x00, x10, v), Lerp(x01, x11, v), w);
        }

        public static float Gradient(Vector3 p) => Gradient(p.X, p.Y, p.Z);

        /// <summary>Fractal Brownian motion: sum of octaves, normalized to roughly [-1, 1].</summary>
        public static float Fbm(Vector3 p, int octaves = 3, float lacunarity = 2f, float gain = 0.5f)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Gradient(p);
                norm += amp;
                p *= lacunarity;
                amp *= gain;
            }
            return sum / norm;
        }
    }
}
