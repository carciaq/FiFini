using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;

namespace Fifini.Core.SetPieces
{
    /// <summary>
    /// Decides how a shot ended from the ball's path after contact:
    /// <list type="bullet">
    /// <item><b>Goal</b>: the whole ball crosses the goal line between the posts and under the bar (also after hitting
    /// the frame or the wall).</item>
    /// <item><b>Saved</b>: the keeper reported a save (<see cref="NotifySave"/>).</item>
    /// <item><b>Post</b>: the ball hit a post or the crossbar and did not go in.</item>
    /// <item><b>Blocked</b>: the ball hit the wall and did not go in.</item>
    /// <item><b>Over</b> / <b>Wide</b>: the ball crossed the goal line outside the goal, above / beside it, or never
    /// reached it (stopped, went away; see <see cref="Finish"/>).</item>
    /// </list>
    /// Feed it every simulation step with <see cref="Update"/> and every ball bounce with <see cref="OnBounce"/>.
    /// Owned by workstream C2.
    /// </summary>
    public sealed class ShotOutcomeTracker
    {
        /// <summary>Speed under which a grounded ball counts as stopped, m/s.</summary>
        public float StopSpeed = 0.3f;

        /// <summary>The ball is "going away" once it is this much farther from the goal centre than its closest point, m.</summary>
        public float AwayDistance = 3f;

        readonly List<ICollisionShape> _frame = new List<ICollisionShape>();
        readonly List<ICollisionShape> _wall = new List<ICollisionShape>();
        float _radius = 0.11f;
        float _closest = float.PositiveInfinity;
        bool _started;

        public ShotOutcome Outcome { get; private set; } = ShotOutcome.None;
        public bool Decided => Outcome != ShotOutcome.None;
        public bool HitFrame { get; private set; }
        public bool HitWall { get; private set; }
        public bool KeeperSaved { get; private set; }

        /// <summary>True once the ball centre has crossed the goal-line plane (z = 0) toward the goal.</summary>
        public bool CrossedGoalLine { get; private set; }

        /// <summary>Ball centre where it last crossed the plane z = 0 toward the goal (interpolated between the two
        /// step positions around the crossing). Only meaningful when <see cref="CrossedGoalLine"/> is true; for a goal,
        /// <c>GoalZone.ToGoalMouthUv(GoalLinePoint, radius)</c> gives where it went in.</summary>
        public Vector3 GoalLinePoint { get; private set; }

        /// <summary>Starts tracking a new shot.</summary>
        public void Begin(IEnumerable<ICollisionShape> goalFrame, IEnumerable<ICollisionShape> wall, float ballRadius)
        {
            _frame.Clear();
            _wall.Clear();
            if (goalFrame != null) _frame.AddRange(goalFrame);
            if (wall != null) _wall.AddRange(wall);
            _radius = ballRadius;
            _closest = float.PositiveInfinity;
            HitFrame = HitWall = KeeperSaved = false;
            CrossedGoalLine = false;
            GoalLinePoint = Vector3.Zero;
            Outcome = ShotOutcome.None;
            _started = true;
        }

        /// <summary>A ball contact (from <c>BallSimulator.Bounced</c>): classified as frame, wall or ground.</summary>
        public void OnBounce(Vector3 contactPoint, Vector3 normal)
        {
            if (!_started || Decided) return;
            if (Touches(_frame, contactPoint)) HitFrame = true;
            else if (Touches(_wall, contactPoint)) HitWall = true;
        }

        static bool Touches(List<ICollisionShape> shapes, Vector3 point)
        {
            for (int i = 0; i < shapes.Count; i++)
                if (shapes[i].Intersect(point, 0.03f, out _, out _)) return true;
            return false;
        }

        /// <summary>The keeper parried or caught the ball.</summary>
        public void NotifySave()
        {
            if (!_started || Decided) return;
            KeeperSaved = true;
            Outcome = ShotOutcome.Saved;
        }

        /// <summary>One step of ball motion. Returns the outcome once decided (None before).</summary>
        public ShotOutcome Update(Vector3 previous, Vector3 current, Vector3 velocity, bool onGround)
        {
            if (!_started || Decided) return Outcome;

            if (TryCrossPlaneZ(previous, current, 0f, out Vector3 onLine))
            {
                CrossedGoalLine = true;
                GoalLinePoint = onLine;
            }

            // Whole ball over the goal line: centre at Z = −radius.
            float line = -_radius;
            if (previous.Z > line && current.Z <= line)
            {
                float f = (previous.Z - line) / (previous.Z - current.Z);
                Vector3 p = Vector3.Lerp(previous, current, f);
                bool between = MathF.Abs(p.X) < PitchGeometry.GoalWidth / 2f;
                bool under = p.Y < PitchGeometry.GoalHeight;
                if (between && under)
                {
                    Outcome = ShotOutcome.Goal;
                    if (!CrossedGoalLine)
                    {
                        // Started behind z = 0 (cannot happen for a real set piece): use this crossing instead.
                        CrossedGoalLine = true;
                        GoalLinePoint = new Vector3(p.X, p.Y, 0f);
                    }
                }
                else Outcome = Missed(under ? ShotOutcome.Wide : ShotOutcome.Over);
                return Outcome;
            }

            // Horizontal distance to the goal centre: a corner starts on the goal line but still approaches the goal.
            float dist = new Vector2(current.X, current.Z).Length();
            _closest = MathF.Min(_closest, dist);
            bool stopped = onGround && velocity.Length() < StopSpeed;
            bool away = dist > _closest + AwayDistance;
            if (stopped || away) Outcome = Missed(ShotOutcome.Wide);
            return Outcome;
        }

        /// <summary>
        /// True if the segment <paramref name="previous"/> → <paramref name="current"/> crosses the plane
        /// z = <paramref name="planeZ"/> moving toward −Z (from in front of it to on/behind it); <paramref name="point"/>
        /// is the linear interpolation at the plane (its Z is exactly <paramref name="planeZ"/>).
        /// </summary>
        public static bool TryCrossPlaneZ(Vector3 previous, Vector3 current, float planeZ, out Vector3 point)
        {
            point = default;
            if (!(previous.Z > planeZ && current.Z <= planeZ)) return false;
            float f = (previous.Z - planeZ) / (previous.Z - current.Z);
            point = Vector3.Lerp(previous, current, f);
            point.Z = planeZ;
            return true;
        }

        /// <summary>Forces a decision (e.g. when the flight times out).</summary>
        public ShotOutcome Finish()
        {
            if (!Decided) Outcome = Missed(ShotOutcome.Wide);
            return Outcome;
        }

        /// <summary>A miss is reported as Post or Blocked if the frame or the wall touched the ball first.</summary>
        ShotOutcome Missed(ShotOutcome plain)
        {
            if (HitFrame) return ShotOutcome.Post;
            if (HitWall) return ShotOutcome.Blocked;
            return plain;
        }
    }
}
