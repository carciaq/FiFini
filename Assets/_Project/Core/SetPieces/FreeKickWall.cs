using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;

namespace Fifini.Core.SetPieces
{
    /// <summary>
    /// The defensive wall as ball obstacles: one vertical <see cref="CapsuleShape"/> per player, laid out by
    /// <see cref="SetPieceRules.WallPositions"/>. The players can jump (<see cref="SetJumpHeight"/>), which lifts the
    /// capsules and gives them a surface velocity so the ball bounces off a moving wall correctly.
    /// Owned by workstream C2.
    /// </summary>
    public sealed class FreeKickWall
    {
        public const int MaxPlayers = 6;

        /// <summary>Body height of a wall player, m.</summary>
        public float PlayerHeight = 1.82f;

        /// <summary>Capsule radius (shoulder half-width), m.</summary>
        public float PlayerRadius = 0.24f;

        /// <summary>Centre-to-centre distance between neighbours, m.</summary>
        public float Spacing = 0.5f;

        /// <summary>Restitution is the ball's; this is the friction of a shirt/body against the ball.</summary>
        public float Friction = 0.5f;

        readonly List<CapsuleShape> _shapes = new List<CapsuleShape>();
        readonly List<Vector3> _feet = new List<Vector3>();
        readonly HashSet<CapsuleShape> _owned = new HashSet<CapsuleShape>();
        float _jump;

        /// <summary>Capsules of the active players (count = <see cref="Count"/>).</summary>
        public IReadOnlyList<CapsuleShape> Shapes => _shapes;

        /// <summary>Ground positions of the active players.</summary>
        public IReadOnlyList<Vector3> Feet => _feet;

        public int Count => _shapes.Count;

        /// <summary>Current jump height (feet above ground), m.</summary>
        public float JumpHeight => _jump;

        /// <summary>Places <paramref name="players"/> (0..<see cref="MaxPlayers"/>) for a kick from <paramref name="ball"/>.</summary>
        public void Layout(Vector3 ball, int players, Vector3 goalCentre = default)
        {
            players = System.Math.Clamp(players, 0, MaxPlayers);
            _feet.Clear();
            _feet.AddRange(SetPieceRules.WallPositions(ball, players, Spacing, PitchGeometry.WallDistance, goalCentre));
            while (_shapes.Count < players)
            {
                var c = new CapsuleShape();
                _owned.Add(c);
                _shapes.Add(c);
            }
            while (_shapes.Count > players) _shapes.RemoveAt(_shapes.Count - 1);
            _jump = 0f;
            UpdateShapes(Vector3.Zero);
            SyncObstacles();
        }

        /// <summary>Lifts every player by <paramref name="height"/>; <paramref name="verticalSpeed"/> is the surface velocity.</summary>
        public void SetJumpHeight(float height, float verticalSpeed = 0f)
        {
            _jump = MathF.Max(0f, height);
            UpdateShapes(new Vector3(0f, verticalSpeed, 0f));
        }

        /// <summary>Jump profile: a parabola of height <paramref name="peak"/> lasting <paramref name="duration"/> s.
        /// Returns (height, vertical speed) at <paramref name="t"/> seconds after take-off.</summary>
        public static (float height, float speed) JumpProfile(float t, float peak = 0.45f, float duration = 0.6f)
        {
            if (t <= 0f || t >= duration) return (0f, 0f);
            float x = t / duration;                       // 0..1
            float h = 4f * peak * x * (1f - x);
            float v = 4f * peak * (1f - 2f * x) / duration;
            return (h, v);
        }

        void UpdateShapes(Vector3 velocity)
        {
            for (int i = 0; i < _shapes.Count; i++)
            {
                var s = _shapes[i];
                Vector3 foot = _feet[i] + new Vector3(0f, _jump, 0f);
                s.Radius = PlayerRadius;
                s.A = foot + new Vector3(0f, PlayerRadius, 0f);
                s.B = foot + new Vector3(0f, PlayerHeight - PlayerRadius, 0f);
                s.VelocityA = velocity;
                s.VelocityB = velocity;
                s.Friction = Friction;
            }
        }

        BallSimulator _attached;

        /// <summary>Makes the capsules obstacles of <paramref name="ball"/>; later layouts keep its obstacle list in sync.</summary>
        public void Attach(BallSimulator ball)
        {
            if (_attached != null && _attached != ball) Detach();
            _attached = ball;
            SyncObstacles();
        }

        /// <summary>Removes every capsule from the attached ball's obstacles.</summary>
        public void Detach()
        {
            if (_attached != null)
                _attached.Obstacles.RemoveAll(o => o is CapsuleShape c && _owned.Contains(c));
            _attached = null;
        }

        public bool Attached => _attached != null;

        void SyncObstacles()
        {
            if (_attached == null) return;
            _attached.Obstacles.RemoveAll(o => o is CapsuleShape c && _owned.Contains(c) && !_shapes.Contains(c));
            foreach (var s in _shapes)
                if (!_attached.Obstacles.Contains(s)) _attached.Obstacles.Add(s);
        }

        /// <summary>True if <paramref name="shape"/> is one of this wall's capsules.</summary>
        public bool Owns(ICollisionShape shape) => shape is CapsuleShape c && _shapes.Contains(c);
    }
}
