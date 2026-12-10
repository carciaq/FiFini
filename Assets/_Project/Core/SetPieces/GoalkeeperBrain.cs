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
        /// <summary>Seconds after contact when the keeper starts his dive or jump: the reaction delay, or later when the
        /// ball takes longer than the dive (he waits, so his hands arrive with the ball and not before it).</summary>
        public float StartDelay;
        /// <summary>Duration of the dive/jump from its start to the hands reaching <see cref="Intercept"/>, s.</summary>
        public float MoveDuration;
        /// <summary>Where the hands go: the crossing point if the keeper saves it, as far toward it as he can reach if
        /// not, and short of it (<see cref="GoalkeeperBrain.BeatenShortfall"/>) if he could have reached it but is beaten.</summary>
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
    /// hard the ball is to reach: easy balls are saved by almost any keeper (<see cref="SaveChance"/>). A dive covers <see cref="DiveReach"/> in <see cref="DiveTime"/>; the hands start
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

        /// <summary>Balls up to this <see cref="KeeperDecision.Difficulty"/> are easy: near the keeper, or slow enough to get to.</summary>
        public float EasyDifficulty = 0.4f;

        /// <summary>Chance of saving an easy ball = skill^this: high even for a weak keeper (skill 0.3 → 92%).</summary>
        public float EasyExponent = 0.07f;

        /// <summary>How much harder edge-of-reach balls are to save at skill &lt; 1 (0 = no effect): added to the exponent
        /// from <see cref="EasyDifficulty"/> to the edge of the reach.</summary>
        public float EdgePenalty = 1.5f;

        /// <summary>Height up to which a ball straight at the keeper needs no reaching (feet, legs, body, hands), m.</summary>
        public float BodyHeight = 1.7f;

        /// <summary>A dive up to a high ball covers less than a flat one: height above <see cref="CentreHeight"/> counts
        /// this many times.</summary>
        public float HighDiveFactor = 1.8f;

        /// <summary>Side steps before the dive when the ball takes long enough (free kicks): speed, m/s, and most ground
        /// covered, m. Added to the reach.</summary>
        public float StepSpeed = 2.5f, MaxStepReach = 0.6f;

        /// <summary><see cref="HighDiveFactor"/> once the keeper has had <see cref="SetTime"/> s to spare to get set under
        /// the ball.</summary>
        public float SetHighDiveFactor = 1.3f, SetTime = 0.3f;

        /// <summary>Time from deciding to catch a ball close to him to having the hands there, s.</summary>
        public float CatchTime = 0.35f;

        /// <summary>Reaction to a ball that changes direction off the wall, s (<see cref="Decide"/> again from there).</summary>
        public float DeflectionReaction = 0.12f;

        /// <summary>How far short of the ball the hands stay when the keeper is beaten by a ball in his reach, m.</summary>
        public float BeatenShortfall = 0.45f;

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
        /// <param name="reactionDelay">Shortest time before the keeper moves, s (<see cref="SetPieceConfig.GoalkeeperReaction"/>).</param>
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
            float spare = MathF.Max(0f, moveTime - DiveTime);   // time left before he has to dive
            float steps = MathF.Min(MaxStepReach, spare * StepSpeed);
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
                needed = new Vector2(MathF.Max(0f, MathF.Abs(dx) - steps), vertical).Length();
                available = StandingReach;
            }
            else if (d.Action == KeeperAction.Stay)
            {
                // Body and legs cover the low balls; the hands only have to go up for the high ones.
                needed = new Vector2(dx, MathF.Max(0f, c.Y - BodyHeight)).Length();
                available = StandingReach + 0.3f * DiveReach * progress;   // a step / short lunge
            }
            else
            {
                float set = SetTime > 0f ? System.Math.Clamp(spare / SetTime, 0f, 1f) : 1f;
                float high = HighDiveFactor + (SetHighDiveFactor - HighDiveFactor) * set;
                needed = new Vector2(dx, c.Y > CentreHeight ? (c.Y - CentreHeight) * high : c.Y - CentreHeight).Length();
                available = StandingReach + DiveReach * progress + steps;
            }

            d.Difficulty = available > 1e-4f ? needed / available : float.PositiveInfinity;
            d.Reachable = d.Difficulty <= 1f;
            d.MoveDuration = MathF.Max(0.05f, MathF.Min(d.Action == KeeperAction.Stay ? CatchTime : DiveTime, moveTime));
            if (moveTime > d.MoveDuration) d.StartDelay = d.Crossing.Time - d.MoveDuration;
            // Hands go to the ball, or as far toward it as the reach allows.
            float distance = toBall.Length();
            Vector3 dir = distance > 1e-4f ? toBall / distance : Vector3.Zero;
            d.Intercept = d.Reachable ? new Vector3(c.X, c.Y, LineZ) : centre + dir * MathF.Min(available, distance);

            if (d.Reachable && d.Crossing.OnTarget)
            {
                d.SaveProbability = SaveChance(skill, d.Difficulty);
                double roll = new Random(seed).NextDouble();
                d.WillSave = d.SaveProbability >= 1f || roll < d.SaveProbability;
                if (!d.WillSave) d.Intercept = centre + dir * MathF.Max(0f, distance - BeatenShortfall);
            }
            return d;
        }

        /// <summary>
        /// The ball came off the wall: if the keeper has not started his dive yet, he plans again for the new path with
        /// <see cref="DeflectionReaction"/>. <paramref name="elapsed"/> = seconds since contact; the new
        /// <see cref="KeeperDecision.StartDelay"/> still counts from contact. Returns false (plan unchanged) if he is
        /// already committed.
        /// </summary>
        public bool ReactToDeflection(ref KeeperDecision decision, BallState ball, BallParams p, PhysicsEnvironment env,
                                      float time, float elapsed, float skill, int seed, float dt = 1f / 120f)
        {
            if (decision.Crossing.Crosses && elapsed >= decision.StartDelay) return false;
            decision = Decide(ball, p, env, time, skill, DeflectionReaction, seed, dt);
            decision.StartDelay += elapsed;
            return true;
        }

        /// <summary>
        /// Chance of saving a ball of the given <see cref="KeeperDecision.Difficulty"/>: skill^k, with k =
        /// <see cref="EasyExponent"/> for easy balls rising smoothly to <see cref="EasyExponent"/> +
        /// <see cref="EdgePenalty"/> at the edge of the reach. So every keeper stops the easy ones, and skill decides the
        /// hard ones. Skill 0 never saves, skill 1 saves everything in reach; 0 out of reach.
        /// </summary>
        public float SaveChance(float skill, float difficulty)
        {
            skill = System.Math.Clamp(skill, 0f, 1f);
            if (!(difficulty <= 1f) || skill <= 0f) return 0f;
            float t = System.Math.Clamp((difficulty - EasyDifficulty) / MathF.Max(1e-3f, 1f - EasyDifficulty), 0f, 1f);
            t = t * t * (3f - 2f * t);
            return MathF.Pow(skill, MathF.Max(0f, EasyExponent + EdgePenalty * t));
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
