using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;

namespace Fifini.Core.Game
{
    /// <summary>Result of <see cref="LevelPlayability.Estimate"/> for one level.</summary>
    public struct LevelPlayabilityResult
    {
        /// <summary>Intents simulated.</summary>
        public int Total;
        /// <summary>Intents that score on an open goal (no wall, no keeper) — the same count as <see cref="LevelShotTuning.Sweep"/>.</summary>
        public int OpenGoals;
        /// <summary>Open-goal goals inside the target zone (= <see cref="OpenGoals"/> without a zone).</summary>
        public int OpenZoneGoals;
        /// <summary>Goals that also clear the (jumping) wall, keeper ignored.</summary>
        public int PastWallGoals;
        /// <summary>Expected goals with wall and keeper: every goal that clears the wall counts
        /// 1 − the keeper's save probability (<see cref="GoalkeeperBrain.Decide"/>).</summary>
        public float ExpectedGoals;
        /// <summary><see cref="ExpectedGoals"/> restricted to the target zone.</summary>
        public float ExpectedZoneGoals;

        public float OpenGoalShare => Total > 0 ? OpenGoals / (float)Total : 0f;
        public float OpenZoneShare => Total > 0 ? OpenZoneGoals / (float)Total : 0f;
        public float PastWallShare => Total > 0 ? PastWallGoals / (float)Total : 0f;
        /// <summary>Share of the intent space that scores against wall and keeper (expected value).</summary>
        public float GoalShare => Total > 0 ? ExpectedGoals / Total : 0f;
        /// <summary>Share of the intent space that scores inside the target zone against wall and keeper — what the
        /// level target needs (= <see cref="GoalShare"/> without a zone).</summary>
        public float ZoneShare => Total > 0 ? ExpectedZoneGoals / Total : 0f;
    }

    /// <summary>
    /// G3c: headless playability estimate of a level with its wall and goalkeeper — the intent sweep of
    /// <see cref="LevelShotTuning.Sweep"/> (same grid, same launch model, the level's wind at turbulence 0) plus:
    /// <list type="bullet">
    /// <item><b>Wall</b>: <see cref="FreeKickWall"/> laid out for the level (same capsules, spacing and 9.15 m distance as
    /// the runtime). The players jump as the runtime director makes them: <see cref="FreeKickWall.JumpProfile"/>
    /// starting <see cref="WallJumpDelay"/> after contact (≈ 0.45 m at its peak). A ball that touches a capsule is
    /// counted as blocked (deflections that still go in are ignored).</item>
    /// <item><b>Goalkeeper</b>: <see cref="GoalkeeperBrain.Decide"/> itself (its own free-flight prediction, reaction delay
    /// = <see cref="LevelDefinition.KeeperReaction"/>, dive reach/time, skill = <see cref="LevelDefinition.KeeperSkill"/>).
    /// Instead of rolling the save, every goal counts <c>1 − SaveProbability</c>, so the estimate is an expected value
    /// and does not depend on a seed.</item>
    /// </list>
    /// Limits: the goal frame is not modelled (a goal needs the whole ball inside the posts and under the bar, so post
    /// hits are misses), the keeper's body never blocks a shot it does not plan to save (as in the runtime), and the
    /// estimate measures a uniform grid over the intent space, not a player's skill: a share of 5% means 1 in 20 random
    /// swipes in the reachable range scores, which an aiming player beats easily. Use it to compare levels.
    /// </summary>
    public static class LevelPlayability
    {
        /// <summary>Seconds after contact when the wall jumps (as <c>SetPieceDirector</c>).</summary>
        public const float WallJumpDelay = 0.05f;

        /// <summary>Estimate with the level's own tuning (<see cref="LevelShotTuning.For"/>).</summary>
        public static LevelPlayabilityResult Estimate(LevelDefinition level, BallParams ball = null,
                                                      int aimSteps = 25, int powerSteps = 7, int curveSteps = 9,
                                                      int liftSteps = 13, float dt = 1f / 120f) =>
            Estimate(level, LevelShotTuning.For(level), ball, aimSteps, powerSteps, curveSteps, liftSteps, dt);

        /// <summary>
        /// Sweeps the intent grid (as <see cref="LevelShotTuning.Sweep"/>) and flies each launch past the level's wall
        /// toward the goal line; goals that clear the wall are weighted by the keeper's chance of not saving them.
        /// </summary>
        public static LevelPlayabilityResult Estimate(LevelDefinition level, ShotTuning tuning, BallParams ball = null,
                                                      int aimSteps = 25, int powerSteps = 7, int curveSteps = 9,
                                                      int liftSteps = 13, float dt = 1f / 120f)
        {
            if (level == null) throw new ArgumentNullException(nameof(level));
            ball ??= new BallParams();
            var wind = new WindSettings { Turbulence = 0f };
            LevelShotTuning.ApplyWind(wind, level);
            // With turbulence 0 the noise field is a constant vector (speed × heading); sample it once.
            var env = new PhysicsEnvironment(new SteadyWind(new NoiseWindField(wind).Sample(Vector3.Zero, 0f)));
            var launchModel = new ShotLaunchModel();
            tuning.ApplyTo(null, launchModel);

            Vector3 start = LevelShotTuning.BallCentre(level, ball.Radius);
            ShotContext ctx = ShotContext.BehindBall(start);
            GoalZone zone = level.Target != null ? level.Target.Zone : null;
            float maxAim = tuning.MaxAimAngleDegrees * MathF.PI / 180f;

            var wall = new FreeKickWall();
            int players = level.Type == SetPieceType.FreeKick ? System.Math.Clamp(level.WallPlayers, 0, FreeKickWall.MaxPlayers) : 0;
            wall.Layout(new Vector3(level.BallPosition.X, 0f, level.BallPosition.Z), players);
            var brain = level.Goalkeeper ? new GoalkeeperBrain() : null;
            float skill = System.Math.Clamp(level.KeeperSkill, 0f, 1f);
            float reaction = MathF.Max(0f, level.KeeperReaction);

            var result = new LevelPlayabilityResult();
            for (int a = 0; a < aimSteps; a++)
            {
                float angle = -maxAim + 2f * maxAim * Fraction(a, aimSteps);
                Vector3 dir = ctx.AimForward * MathF.Cos(angle) + ctx.ScreenRight * MathF.Sin(angle);
                for (int pw = 0; pw < powerSteps; pw++)
                for (int c = 0; c < curveSteps; c++)
                for (int l = 0; l < liftSteps; l++)
                {
                    var intent = new ShotIntent
                    {
                        Direction = dir,
                        Power = Fraction(pw, powerSteps),
                        Curve = -1f + 2f * Fraction(c, curveSteps),
                        Lift = Fraction(l, liftSteps),
                    };
                    ShotLaunch launch = launchModel.ToLaunch(intent, ctx, ball);
                    result.Total++;
                    if (!Fly(launch, start, ball, env, wall, dt, out Vector3 point, out bool blocked)) continue;
                    Vector2 uv = GoalZone.ToGoalMouthUv(point, ball.Radius);
                    if (!LevelShotTuning.InsideGoalMouth(uv)) continue;
                    bool inZone = zone == null || zone.Contains(uv);
                    result.OpenGoals++;
                    if (inZone) result.OpenZoneGoals++;
                    if (blocked) continue;
                    result.PastWallGoals++;

                    float score = 1f;
                    if (brain != null)
                    {
                        var s = new BallState(start) { Velocity = launch.Velocity, AngularVelocity = launch.AngularVelocity };
                        KeeperDecision d = brain.Decide(s, ball, env, 0f, skill, reaction, 0, dt);
                        score = 1f - d.SaveProbability;   // 0 unless reachable and on target
                    }
                    result.ExpectedGoals += score;
                    if (inZone) result.ExpectedZoneGoals += score;
                }
            }
            return result;
        }

        /// <summary>Estimates every level of <paramref name="levels"/> (default grid).</summary>
        public static List<LevelPlayabilityResult> EstimateAll(IReadOnlyList<LevelDefinition> levels, BallParams ball = null)
        {
            var list = new List<LevelPlayabilityResult>(levels.Count);
            foreach (var l in levels) list.Add(Estimate(l, ball));
            return list;
        }

        /// <summary>
        /// <see cref="LevelShotTuning.TryGoalLineCrossing"/> (same integration, ground bounce/roll and stop conditions)
        /// that also reports whether the ball touched a wall capsule on the way (the flight continues as if it had not,
        /// so the open-goal result stays identical to the sweep's).
        /// </summary>
        static bool Fly(ShotLaunch launch, Vector3 start, BallParams p, PhysicsEnvironment env, FreeKickWall wall,
                        float dt, out Vector3 point, out bool blocked, float maxTime = 4f)
        {
            point = default;
            blocked = false;
            var s = new BallState(start) { Velocity = launch.Velocity, AngularVelocity = launch.AngularVelocity };
            float g = MathF.Abs(env.Gravity.Y);
            int steps = (int)MathF.Ceiling(maxTime / dt);
            bool wallLive = wall.Count > 0;
            float wallZMin = float.MaxValue, wallZMax = float.MinValue;
            if (wallLive)
                foreach (var f in wall.Feet)
                {
                    wallZMin = MathF.Min(wallZMin, f.Z);
                    wallZMax = MathF.Max(wallZMax, f.Z);
                }
            float wallReach = wall.PlayerRadius + p.Radius + 0.05f;
            for (int i = 0; i < steps; i++)
            {
                Vector3 prev = s.Position;
                BallSimulator.StepState(ref s, dt, i * dt, p, env, out _);
                if (s.Position.Y < p.Radius)
                {
                    s.Position.Y = p.Radius;
                    if (s.Velocity.Y < -p.BounceThreshold) s.Velocity.Y = -s.Velocity.Y * p.GroundRestitution;
                    else
                    {
                        s.Velocity.Y = 0f;
                        var h = new Vector3(s.Velocity.X, 0f, s.Velocity.Z);
                        float speed = h.Length();
                        float decel = p.RollingResistance * g * dt;
                        if (speed <= decel) return false;
                        s.Velocity = h * (1f - decel / speed);
                    }
                }
                if (wallLive && !blocked && s.Position.Z <= wallZMax + wallReach && s.Position.Z >= wallZMin - wallReach)
                {
                    float t = (i + 1) * dt;
                    var (jump, _) = FreeKickWall.JumpProfile(t - WallJumpDelay);
                    wall.SetJumpHeight(jump);
                    // Test the step's midpoint too: at 30 m/s the ball moves ~0.25 m per step.
                    Vector3 mid = (prev + s.Position) * 0.5f;
                    foreach (var shape in wall.Shapes)
                        if (shape.Intersect(s.Position, p.Radius, out _, out _) || shape.Intersect(mid, p.Radius, out _, out _))
                        {
                            blocked = true;
                            break;
                        }
                }
                if (ShotOutcomeTracker.TryCrossPlaneZ(prev, s.Position, 0f, out point)) return true;
                if (s.Position.Z > PitchGeometry.ModelledLength + 10f || MathF.Abs(s.Position.X) > PitchGeometry.PitchWidth / 2f + 10f)
                    return false;
            }
            return false;
        }

        sealed class SteadyWind : IWindField
        {
            readonly Vector3 _velocity;
            public SteadyWind(Vector3 velocity) { _velocity = velocity; }
            public Vector3 Sample(Vector3 position, float time) => _velocity;
        }

        static float Fraction(int i, int steps) => steps > 1 ? i / (float)(steps - 1) : 0.5f;
    }
}
