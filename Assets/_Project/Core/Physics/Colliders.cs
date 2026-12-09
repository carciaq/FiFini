using System;
using System.Numerics;
using Fifini.Core.Math;

namespace Fifini.Core.Physics
{
    /// <summary>
    /// Collision shapes used by cloth particles and the ball. Shapes are mutable classes so the Unity side can
    /// move them every frame (e.g. capsules following the player's bones).
    /// </summary>
    public interface ICollisionShape
    {
        /// <summary>
        /// If a sphere of <paramref name="radius"/> at <paramref name="point"/> penetrates the shape, returns true
        /// with the contact normal (pointing out of the shape) and penetration depth (&gt; 0).
        /// </summary>
        bool Intersect(Vector3 point, float radius, out Vector3 normal, out float depth);

        /// <summary>Velocity of the shape's surface at a point (for moving colliders); zero if static.</summary>
        Vector3 SurfaceVelocity(Vector3 point);

        /// <summary>Coulomb friction coefficient, 0..1.</summary>
        float Friction { get; }
    }

    public sealed class PlaneShape : ICollisionShape
    {
        public Vector3 Normal = Vector3.UnitY;
        public float Offset; // plane: dot(Normal, x) = Offset
        public float Friction { get; set; } = 0.6f;

        public bool Intersect(Vector3 point, float radius, out Vector3 normal, out float depth)
        {
            normal = Normal;
            depth = radius - (Vector3.Dot(Normal, point) - Offset);
            return depth > 0f;
        }

        public Vector3 SurfaceVelocity(Vector3 point) => Vector3.Zero;
    }

    public sealed class SphereShape : ICollisionShape
    {
        public Vector3 Center;
        public float Radius = 0.11f;
        public Vector3 Velocity;
        public float Friction { get; set; } = 0.3f;

        public bool Intersect(Vector3 point, float radius, out Vector3 normal, out float depth)
        {
            Vector3 d = point - Center;
            float dist = d.Length();
            depth = Radius + radius - dist;
            normal = dist > VectorUtil.Epsilon ? d / dist : Vector3.UnitY;
            return depth > 0f;
        }

        public Vector3 SurfaceVelocity(Vector3 point) => Velocity;
    }

    /// <summary>Capsule = segment A–B with a radius. Used for goal posts and player limbs.</summary>
    public sealed class CapsuleShape : ICollisionShape
    {
        public Vector3 A, B;
        public float Radius = 0.06f;
        public Vector3 VelocityA, VelocityB;
        public float Friction { get; set; } = 0.4f;

        public float ClosestT(Vector3 point)
        {
            Vector3 ab = B - A;
            float len2 = ab.LengthSquared();
            if (len2 < VectorUtil.Epsilon) return 0f;
            return System.Math.Clamp(Vector3.Dot(point - A, ab) / len2, 0f, 1f);
        }

        public bool Intersect(Vector3 point, float radius, out Vector3 normal, out float depth)
        {
            Vector3 c = Vector3.Lerp(A, B, ClosestT(point));
            Vector3 d = point - c;
            float dist = d.Length();
            depth = Radius + radius - dist;
            normal = dist > VectorUtil.Epsilon ? d / dist : Vector3.UnitY;
            return depth > 0f;
        }

        public Vector3 SurfaceVelocity(Vector3 point) => Vector3.Lerp(VelocityA, VelocityB, ClosestT(point));
    }
}
