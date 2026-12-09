using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;

namespace Fifini.Core.SetPieces
{
    /// <summary>What the goalkeeper does. Left = toward −X (the left post seen from the kicker, u = 0).</summary>
    public enum KeeperAction { Stay, DiveLeft, DiveRight, Jump }

    /// <summary>Where and when the ball crosses the keeper's plane (predicted free flight).</summary>
    public struct GoalCrossing
    {
        /// <summary>False if the ball never reaches the plane in the prediction window (stops, goes away).</summary>
        public bool Crosses;
        /// <summary>Ball centre on the plane.</summary>
        public Vector3 Point;
        /// <summary>Seconds after the prediction start.</summary>
        public float Time;
        /// <summary>True if the crossing point is inside the goal mouth (between posts, under the bar).</summary>
        public bool OnTarget;
    }

    /// <summary>The keeper's plan for one shot.</summary>
    public struct KeeperDecision
    {
        public GoalCrossing Crossing;
        public KeeperAction Action;
        /// <summary>Seconds after contact when the keeper starts moving (= reaction delay).</summary>
        public float StartDelay;
        /// <summary>Duration of the dive/jump from its start to the hands reaching <see cref="Intercept"/>, s.</summary>
        public float MoveDuration;
        /// <summary>Where the hands go (the crossing point, or as far toward it as the keeper can reach).</summary>
        public Vector3 Intercept;
        /// <summary>The ball is within reach at the crossing time.</summary>
        public bool Reachable;
        /// <summary>Needed / available reach (0 = straight at the keeper, 1 = edge of reach, &gt; 1 = out of reach).</summary>
        public float Difficulty;
        /// <summary>Probability of a save that was rolled against (0 if unreachable).</summary>
        public float SaveProbability;
        /// <summary>The keeper saves this shot.</summary>
        public bool WillSave;
    }

    /// <summary>
    /// Goalkeeper decisions: predicts where the ball crosses the keeper's plane by integrating the ball's free flight
    /// with <see cref="BallSimulator.StepState"/> (same forces and time step as the live ball), chooses a dive
    /// left/right, a jump or staying, waits the reaction delay and decides save vs. no save from the skill and how
    /// hard the ball is to reach. A dive covers <see cref="DiveReach"/> in <see cref="DiveTime"/>; the hands start
    /// <see cref="StandingReach"/> from the keeper's centre. Deterministic for a given seed. Owned by workstream C2.
    /// </summary>
    public sealed class GoalkeeperBrain
    {
        /// <summary>Keeper stands on this Z plane (slightly off the goal line), centred at X = <see cref="HomeX"/>.</summary>
        public float LineZ = 0.3f;
        public float HomeX;

        /// <summary>Height of the keeper's centre of mass when set, m.</summary>
        public float CentreHeight = 1.0f;

        /// <summary>Reach without moving the feet (arm span / 2 + lean), m.</summary>
        public float StandingReach = 0.9f;

        /// <summary>Extra distance a full dive covers, m, and the time it takes, s.</summary>
        public float DiveReach = 2.5f, DiveTime = 0.6f;

        /// <summary>Highest point the hands reach in a standing jump, m.</summary>
        public float JumpReachHeight = 2.7f;

        /// <summary>Lateral offset handled by stepping/standing instead of diving, m.</summary>
        public float StayLateral = 0.6f;

        /// <summary>Balls crossing higher than this (and close to the keeper) need a jump, m.</summary>
        public float JumpThreshold = 1.9f;

        /// <summary>How much harder edge-of-reach balls are to save at skill &lt; 1 (0 = no effect).</summary>
        public float EdgePenalty = 0.8f;

        /// <summary>Prediction window, s.</summary>
        public float MaxPredictionTime = 4f;

        /// <summary>A planned save only happens if the ball passes within this distance of the predicted crossing, m
        /// (a deflection off the wall or the post moves it away from where the keeper went).</summary>
        public float ParryTolerance = 0.5f;

        /// <summary>
        /// Predicts the crossing of the plane Z = <paramref name="planeZ"/> from <paramref name="start"/> (free flight,
        /// no obstacles). Grounded balls keep rolling (simple rolling resistance) so low shots are predicted too.
        /// </summary>
        public static GoalCrossing PredictCrossing(BallState start, BallParams p, PhysicsEnvironment env, float startTime,
                                                   float planeZ, float dt = 1f / 120f, float maxTime = 4f)
        {
            var result = new GoalCrossing();
            var s = start;
            float g = MathF.Abs(env.Gravity.Y);
            float prevDist = s.Position.Z - planeZ;
            if (s.Velocity.Z >= -1e-3f && prevDist > 0f) return result;   // not moving toward the goal
            for (float t = 0f; t < maxTime; t += dt)
            {
                Vector3 prev = s.Position;
                BallSimulator.StepState(ref s, dt, startTime + t, p, env, out _);
                if (s.Position.Y < p.Radius)
                {
                    // Ground: crude bounce/roll, enough to know where a low shot ends up.
                    s.Position.Y = p.Radius;
                    if (s.Velocity.Y < -p.BounceThreshold) s.Velocity.Y = -s.Velocity.Y * p.GroundRestitution;
                    else
                    {
                        s.Velocity.Y = 0f;
                        Vector3 h = new Vector3(s.Velocity.X, 0f, s.Velocity.Z);
                        float speed = h.Length();
                        float decel = p.RollingResistance * g * dt;
                        if (speed <= decel) return result;   // stops before the goal
                        s.Velocity = h * (1f - decel / speed);
                    }
                }
                float dist = s.Position.Z - planeZ;
                if (prevDist > 0f && dist <= 0f)
                {
                    float f = prevDist / (prevDist - dist);
                    result.Crosses = true;
                    result.Point = Vector3.Lerp(prev, s.Position, f);
                    result.Point.Z = planeZ;
                    result.Time = t + f * dt;
                    result.OnTarget = MathF.Abs(result.Point.X) <= PitchGeometry.GoalWidth / 2f
                                      && result.Point.Y <= PitchGeometry.GoalHeight;
                    return result;
                }
                prevDist = dist;
            }
            return result;
        }

        /// <summary>
        /// Plans the keeper's response to a ball just after contact.
        /// </summary>
        /// <param name="ballAfterContact">Ball state right after the kick.</param>
        /// <param name="skill">0 = never saves, 1 = saves everything reachable (<see cref="SetPieceConfig.GoalkeeperSkill"/>).</param>
        /// <param name="reactionDelay">Seconds before the keeper moves (<see cref="SetPieceConfig.GoalkeeperReaction"/>).</param>
        /// <param name="seed">Seed of the save roll: same inputs + same seed = same decision.</param>
        public KeeperDecision Decide(BallState ballAfterContact, BallParams p, PhysicsEnvironment env, float startTime,
                                     float skill, float reactionDelay, int seed, float dt = 1f / 120f)
        {
            p ??= new BallParams();
            env ??= new PhysicsEnvironment();
            var d = new KeeperDecision
            {
                Crossing = PredictCrossing(ballAfterContact, p, env, startTime, LineZ, dt, MaxPredictionTime),
                StartDelay = MathF.Max(0f, reactionDelay),
                Action = KeeperAction.Stay,
                Intercept = new Vector3(HomeX, CentreHeight, LineZ),
                Difficulty = float.PositiveInfinity,
            };
            if (!d.Crossing.Crosses) return d;

            Vector3 c = d.Crossing.Point;
            float dx = c.X - HomeX;
            bool close = MathF.Abs(dx) <= StayLateral;
            if (close) d.Action = c.Y > JumpThreshold ? KeeperAction.Jump : KeeperAction.Stay;
            else d.Action = dx < 0f ? KeeperAction.DiveLeft : KeeperAction.DiveRight;

            // Reach available at the crossing time: standing reach + dive progress after the reaction delay.
            float moveTime = MathF.Max(0f, d.Crossing.Time - d.StartDelay);
            float progress = DiveTime > 0f ? System.Math.Clamp(moveTime / DiveTime, 0f, 1f) : 1f;
            Vector3 centre = new Vector3(HomeX, CentreHeight, LineZ);
            Vector3 toBall = new Vector3(c.X, c.Y, LineZ) - centre;
            float needed = toBall.Length();
            float available;
            if (d.Action == KeeperAction.Jump)
            {
                // A jump lifts the hands up to JumpReachHeight; the lateral part is the standing reach.
                float lift = (JumpReachHeight - (CentreHeight + StandingReach)) * progress;
                float vertical = MathF.Max(0f, c.Y - (CentreHeight + lift));
                needed = new Vector2(dx, vertical).Length();
                available = StandingReach;
            }
            else if (d.Action == KeeperAction.Stay)
            {
                available = StandingReach + 0.3f * DiveReach * progress;   // a step / short lunge
            }
            else
            {
                available = StandingReach + DiveReach * progress;
            }

            d.Difficulty = available > 1e-4f ? needed / available : float.PositiveInfinity;
            d.Reachable = d.Difficulty <= 1f;
            d.MoveDuration = d.Action == KeeperAction.Stay ? MathF.Min(0.25f, moveTime)
                                                           : MathF.Max(0.05f, MathF.Min(DiveTime, moveTime));
            // Hands go to the ball, or as far toward it as the reach allows.
            Vector3 dir = needed > 1e-4f ? Vector3.Normalize(toBall) : Vector3.Zero;
            d.Intercept = d.Reachable ? new Vector3(c.X, c.Y, LineZ) : centre + dir * available;

            if (d.Reachable && d.Crossing.OnTarget)
            {
                skill = System.Math.Clamp(skill, 0f, 1f);
                float r = System.Math.Clamp(d.Difficulty, 0f, 1f);
                d.SaveProbability = System.Math.Clamp(skill - (1f - skill) * EdgePenalty * r * r, 0f, 1f);
                double roll = new Random(seed).NextDouble();
                d.WillSave = d.SaveProbability >= 1f || roll < d.SaveProbability;
            }
            return d;
        }

        /// <summary>
        /// True if a ball now at <paramref name="ballPosition"/> (on or near the keeper's plane) can be parried under
        /// decision <paramref name="d"/>: the keeper planned a save and the ball is within <see cref="ParryTolerance"/>
        /// of the predicted crossing point (measured in the plane, X and Y).
        /// </summary>
        public bool CanParry(in KeeperDecision d, Vector3 ballPosition)
        {
            if (!d.WillSave || !d.Crossing.Crosses) return false;
            var off = new Vector2(ballPosition.X - d.Crossing.Point.X, ballPosition.Y - d.Crossing.Point.Y);
            return off.Length() <= ParryTolerance;
        }

        /// <summary>
        /// Velocity of the ball after the keeper parries it at the intercept: pushed back out and away from the goal
        /// centre, losing most of its speed.
        /// </summary>
        public static Vector3 ParryVelocity(Vector3 ballVelocity, Vector3 ballPosition)
        {
            float speed = ballVelocity.Length();
            float side = ballPosition.X >= 0f ? 1f : -1f;
            float outward = MathF.Max(3f, 0.35f * speed);
            return new Vector3(side * 0.25f * speed, MathF.Max(1.5f, 0.15f * speed), outward);
        }
    }
}
