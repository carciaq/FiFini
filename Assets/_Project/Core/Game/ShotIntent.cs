using System.Numerics;
using Fifini.Core.Ball;

namespace Fifini.Core.Game
{
    /// <summary>
    /// What the player asked for with a swipe, independent of the ball model. Produced by an <see cref="IShotMapper"/>,
    /// turned into velocity + spin by an <see cref="IShotLaunchModel"/> (both G2a).
    /// </summary>
    public struct ShotIntent
    {
        /// <summary>Horizontal launch direction (unit, Y = 0) in pitch coordinates.</summary>
        public Vector3 Direction;

        /// <summary>0 = softest shot, 1 = hardest.</summary>
        public float Power;

        /// <summary>−1..1. Positive bends the ball to the kicker's right (toward −X on a shot at the goal).</summary>
        public float Curve;

        /// <summary>0 = along the ground, 1 = highest launch.</summary>
        public float Lift;

        /// <summary>Copy with every value in range and a valid direction (fallback: <paramref name="fallbackDirection"/>).</summary>
        public ShotIntent Clamped(Vector3 fallbackDirection)
        {
            var d = new Vector3(Direction.X, 0f, Direction.Z);
            float len = d.Length();
            if (!(len > 1e-6f) || !float.IsFinite(len))
            {
                d = new Vector3(fallbackDirection.X, 0f, fallbackDirection.Z);
                len = d.Length();
                d = len > 1e-6f && float.IsFinite(len) ? d / len : -Vector3.UnitZ;
            }
            else d /= len;
            return new ShotIntent
            {
                Direction = d,
                Power = Clamp01(Power),
                Curve = float.IsFinite(Curve) ? System.Math.Clamp(Curve, -1f, 1f) : 0f,
                Lift = Clamp01(Lift),
            };
        }

        static float Clamp01(float v) => float.IsFinite(v) ? System.Math.Clamp(v, 0f, 1f) : 0f;
    }

    /// <summary>Where the shot is taken from and how the aim camera looks at it, so screen motion maps to the pitch.</summary>
    public struct ShotContext
    {
        public Vector3 BallPosition;

        /// <summary>Horizontal unit vector the aim camera looks along (usually ball → goal centre).</summary>
        public Vector3 AimForward;

        /// <summary>Horizontal unit vector of the camera's screen right.</summary>
        public Vector3 ScreenRight;

        /// <summary>Context of a camera straight behind the ball looking at the goal centre.</summary>
        public static ShotContext BehindBall(Vector3 ballPosition)
        {
            var forward = new Vector3(-ballPosition.X, 0f, -ballPosition.Z);
            float len = forward.Length();
            forward = len > 1e-6f ? forward / len : -Vector3.UnitZ;
            // Y up, left-handed like Unity: facing +Z, right is +X → right = (forward.Z, 0, −forward.X).
            var right = new Vector3(forward.Z, 0f, -forward.X);
            return new ShotContext { BallPosition = ballPosition, AimForward = forward, ScreenRight = right };
        }
    }

    /// <summary>Initial ball state for <see cref="BallSimulator.Kick"/>.</summary>
    public struct ShotLaunch
    {
        public Vector3 Velocity;
        public Vector3 AngularVelocity;
    }

    /// <summary>Swipe → intent (G2a: <c>SwipeShotMapper</c>).</summary>
    public interface IShotMapper
    {
        ShotIntent Map(ShotSwipe swipe, ShotContext context);
    }

    /// <summary>Intent → launch velocity and spin for a given ball (G2a).</summary>
    public interface IShotLaunchModel
    {
        ShotLaunch ToLaunch(ShotIntent intent, ShotContext context, BallParams ball);
    }
}
