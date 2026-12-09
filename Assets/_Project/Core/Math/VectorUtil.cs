using System;
using System.Numerics;

namespace Fifini.Core.Math
{
    public static class VectorUtil
    {
        public const float Epsilon = 1e-6f;

        public static Vector3 SafeNormalize(Vector3 v, Vector3 fallback = default)
        {
            float len = v.Length();
            return len > Epsilon ? v / len : fallback;
        }

        public static Vector3 ClampLength(Vector3 v, float max)
        {
            float len = v.Length();
            return len > max && len > Epsilon ? v * (max / len) : v;
        }

        /// <summary>Unit vector on the ground plane (XZ) for a heading in degrees. 0° = +Z, 90° = +X.</summary>
        public static Vector3 HeadingToDirection(float degrees)
        {
            float r = degrees * (MathF.PI / 180f);
            return new Vector3(MathF.Sin(r), 0f, MathF.Cos(r));
        }

        public static bool IsFinite(Vector3 v) =>
            float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }
}
