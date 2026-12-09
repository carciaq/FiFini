using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Ball
{
    /// <summary>
    /// Collision shapes of the goal frame: two posts and the crossbar as capsules, built from
    /// <see cref="PitchGeometry"/>. Posts stand on the goal line (axes in the plane z = 0) with their inner faces at
    /// x = ±GoalWidth/2; the underside of the crossbar is at GoalHeight. The net is cloth (B1), not part of this.
    /// </summary>
    public sealed class GoalFrame
    {
        /// <summary>Coulomb friction of painted aluminium against the ball.</summary>
        public const float DefaultFriction = 0.2f;

        public CapsuleShape LeftPost { get; }
        public CapsuleShape RightPost { get; }
        public CapsuleShape Crossbar { get; }

        /// <summary>Left post, right post, crossbar.</summary>
        public IReadOnlyList<ICollisionShape> Shapes { get; }

        GoalFrame(CapsuleShape left, CapsuleShape right, CapsuleShape bar)
        {
            LeftPost = left;
            RightPost = right;
            Crossbar = bar;
            Shapes = new ICollisionShape[] { left, right, bar };
        }

        /// <param name="origin">Centre of the goal line (world origin in the project convention).</param>
        /// <param name="postRadius">Half the post diameter (regulation 0.06 m).</param>
        /// <param name="friction">Coulomb friction against the ball.</param>
        public static GoalFrame Create(Vector3 origin = default, float postRadius = PitchGeometry.PostDiameter / 2f,
                                       float friction = DefaultFriction)
        {
            float x = PitchGeometry.GoalWidth / 2f + postRadius;
            float top = PitchGeometry.GoalHeight + postRadius;
            var left = new CapsuleShape
            {
                A = origin + new Vector3(-x, 0f, 0f), B = origin + new Vector3(-x, top, 0f),
                Radius = postRadius, Friction = friction,
            };
            var right = new CapsuleShape
            {
                A = origin + new Vector3(x, 0f, 0f), B = origin + new Vector3(x, top, 0f),
                Radius = postRadius, Friction = friction,
            };
            var bar = new CapsuleShape
            {
                A = origin + new Vector3(-x, top, 0f), B = origin + new Vector3(x, top, 0f),
                Radius = postRadius, Friction = friction,
            };
            return new GoalFrame(left, right, bar);
        }

        /// <summary>Adds the three capsules to the simulator's obstacles (once).</summary>
        public void AddTo(BallSimulator ball)
        {
            foreach (var s in Shapes)
                if (!ball.Obstacles.Contains(s)) ball.Obstacles.Add(s);
        }

        public void RemoveFrom(BallSimulator ball)
        {
            foreach (var s in Shapes) ball.Obstacles.Remove(s);
        }
    }
}
