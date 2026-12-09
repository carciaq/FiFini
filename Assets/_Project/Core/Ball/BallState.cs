using System.Numerics;

namespace Fifini.Core.Ball
{
    public struct BallState
    {
        public Vector3 Position;
        /// <summary>m/s</summary>
        public Vector3 Velocity;
        /// <summary>Angular velocity ω, rad/s (axis × rate, right-hand rule).</summary>
        public Vector3 AngularVelocity;
        /// <summary>Accumulated orientation for rendering the panels.</summary>
        public Quaternion Orientation;

        public BallState(Vector3 position)
        {
            Position = position;
            Velocity = Vector3.Zero;
            AngularVelocity = Vector3.Zero;
            Orientation = Quaternion.Identity;
        }
    }

    /// <summary>Breakdown of the forces acting on the ball in the last step, for the force-arrow debug view.</summary>
    public struct BallForces
    {
        public Vector3 Gravity, Drag, Magnus;
        public Vector3 Total => Gravity + Drag + Magnus;
    }
}
