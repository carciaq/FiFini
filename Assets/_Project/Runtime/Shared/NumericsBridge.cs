using UnityEngine;
using NVector3 = System.Numerics.Vector3;
using NQuaternion = System.Numerics.Quaternion;

namespace Fifini.Runtime
{
    /// <summary>
    /// Conversions between System.Numerics (Core) and UnityEngine types. Core coordinates ARE Unity world
    /// coordinates (metres, Y up, origin at the centre of the goal line, +Z into the pitch): no axis flips.
    /// </summary>
    public static class NumericsBridge
    {
        public static Vector3 ToUnity(this NVector3 v) => new Vector3(v.X, v.Y, v.Z);
        public static NVector3 ToNumerics(this Vector3 v) => new NVector3(v.x, v.y, v.z);
        public static Quaternion ToUnity(this NQuaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W);
        public static NQuaternion ToNumerics(this Quaternion q) => new NQuaternion(q.x, q.y, q.z, q.w);

        public static void CopyToUnity(NVector3[] src, Vector3[] dst)
        {
            for (int i = 0; i < src.Length; i++) dst[i] = new Vector3(src[i].X, src[i].Y, src[i].Z);
        }
    }
}
