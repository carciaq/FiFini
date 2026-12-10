using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;

namespace Fifini.Core.Game
{
    /// <summary>
    /// The swipe-mapper and launch-model tunables used for one level (<see cref="LevelShotTuning.For"/>).
    /// <see cref="Defaults"/> are the values of a fresh <see cref="SwipeShotMapper"/> / <see cref="ShotLaunchModel"/>.
    /// </summary>
    public struct ShotTuning
    {
        /// <summary><see cref="SwipeShotMapper.MaxAimAngleDegrees"/>.</summary>
        public float MaxAimAngleDegrees;
        /// <summary><see cref="SwipeShotMapper.AimSensitivity"/> (screen chord angle → aim angle).</summary>
        public float AimSensitivity;
        /// <summary><see cref="ShotLaunchModel.MinSpeed"/> / <see cref="ShotLaunchModel.MaxSpeed"/>, m/s.</summary>
        public float MinSpeed, MaxSpeed;
        /// <summary><see cref="ShotLaunchModel.MinLaunchAngleDegrees"/> / <see cref="ShotLaunchModel.MaxLaunchAngleDegrees"/>.</summary>
        public float MinLaunchAngleDegrees, MaxLaunchAngleDegrees;
        /// <summary><see cref="ShotLaunchModel.MaxSideSpin"/>, rad/s.</summary>
        public float MaxSideSpin;
        /// <summary><see cref="ShotLaunchModel.MaxTopSpin"/>, rad/s.</summary>
        public float MaxTopSpin;
        /// <summary><see cref="ShotLaunchModel.MaxSpinRatio"/>.</summary>
        public float MaxSpinRatio;

        /// <summary>The G2a defaults (read from fresh instances, so they follow G2a's tuning).</summary>
        public static ShotTuning Defaults
        {
            get
            {
                var m = new SwipeShotMapper();
                var l = new ShotLaunchModel();
                return new ShotTuning
                {
                    MaxAimAngleDegrees = m.MaxAimAngleDegrees,
                    AimSensitivity = m.AimSensitivity,
                    MinSpeed = l.MinSpeed,
                    MaxSpeed = l.MaxSpeed,
                    MinLaunchAngleDegrees = l.MinLaunchAngleDegrees,
                    MaxLaunchAngleDegrees = l.MaxLaunchAngleDegrees,
                    MaxSideSpin = l.MaxSideSpin,
                    MaxTopSpin = l.MaxTopSpin,
                    MaxSpinRatio = l.MaxSpinRatio,
                };
            }
        }

        /// <summary>Writes these values into the mapper and the launch model (null arguments are skipped).</summary>
        public void ApplyTo(SwipeShotMapper mapper, ShotLaunchModel launch)
        {
            if (mapper != null)
            {
                mapper.MaxAimAngleDegrees = MaxAimAngleDegrees;
                mapper.AimSensitivity = AimSensitivity;
            }
            if (launch == null) return;
            launch.MinSpeed = MinSpeed;
            launch.MaxSpeed = MaxSpeed;
            launch.MinLaunchAngleDegrees = MinLaunchAngleDegrees;
            launch.MaxLaunchAngleDegrees = MaxLaunchAngleDegrees;
            launch.MaxSideSpin = MaxSideSpin;
            launch.MaxTopSpin = MaxTopSpin;
            launch.MaxSpinRatio = MaxSpinRatio;
        }
    }

    /// <summary>Share of an intent sweep that scores (see <see cref="LevelShotTuning.Sweep"/>).</summary>
    public struct ShotSweepResult
    {
        /// <summary>Intents simulated.</summary>
        public int Total;
        /// <summary>Intents whose ball crosses the goal line inside the goal mouth.</summary>
        public int Goals;
        /// <summary>Goals that are also inside the level's target zone (= <see cref="Goals"/> without a zone).</summary>
        public int ZoneGoals;

        public float GoalShare => Total > 0 ? Goals / (float)Total : 0f;
        public float ZoneShare => Total > 0 ? ZoneGoals / (float)Total : 0f;
    }

    /// <summary>
    /// G2c: per-level setup that is not part of <see cref="LevelDefinition"/>'s data: the swipe/launch tunables
    /// (<see cref="For"/>, <see cref="Configure"/>), the set-piece config (<see cref="ApplySetPiece"/>) and the wind
    /// (<see cref="ApplyWind"/>), plus a headless sweep of the intent space (<see cref="Sweep"/>) used by the tests to
    /// check that every level is playable.
    /// <para><b>Aim range shrinks with distance</b>: the G2a defaults (aim ±40°) are tuned for a penalty; from farther
    /// out the goal mouth covers a smaller angle, so the same swipe precision misses far more. The aim range is
    /// <c>40° × 11 m / distance to the goal centre</c> (never more than the default, never under
    /// <see cref="MinMaxAimAngleDegrees"/>) and the aim sensitivity shrinks with it, so the whole default swipe range
    /// still reaches the limit. Penalties (11 m) keep the defaults exactly.</para>
    /// <para><b>Corners</b>: from the corner arc the ball travels ~34 m almost parallel to the goal line and has to
    /// bend back across it inside a 7.3 m window: with the defaults under 1% of the intent space scores. On top of the
    /// narrow aim, corners get stronger side spin with a higher spin-ratio cap (an arcade inswinger), a lower top
    /// launch angle and (G3c) an even finer aim range (<see cref="CornerMaxAimAngleDegrees"/>). Numbers: <c>GameFlowTuningTests</c> prints the sweep for every catalog level.</para>
    /// </summary>
    public static class LevelShotTuning
    {
        /// <summary>Distance at which the default aim range applies (the penalty spot), m.</summary>
        public const float ReferenceDistance = PitchGeometry.PenaltySpotDistance;
        /// <summary>Smallest aim range either side of the camera's forward, degrees.</summary>
        public const float MinMaxAimAngleDegrees = 12f;
        /// <summary>Side spin at |Curve| = 1 for corners, rad/s (default 55; G3c: 90 → 100, the launch model's limit).</summary>
        public const float CornerMaxSideSpin = 100f;
        /// <summary>Aim range for corners, degrees (G3c). From the corner arc the distance rule gives ~13°; a finer aim
        /// (with the sensitivity scaled to it) puts more of the swipe range on curling shots that can go in.
        /// Corners are the only set piece below <see cref="MinMaxAimAngleDegrees"/>.</summary>
        public const float CornerMaxAimAngleDegrees = 10f;
        /// <summary>Spin-ratio cap for corners (default 0.4).</summary>
        public const float CornerMaxSpinRatio = 0.6f;
        /// <summary>Launch angle at Lift = 1 for corners, degrees (default 28): high lofted corners only clear the bar.</summary>
        public const float CornerMaxLaunchAngleDegrees = 20f;

        /// <summary>Tunables for <paramref name="level"/> (defaults for null).</summary>
        public static ShotTuning For(LevelDefinition level)
        {
            var t = ShotTuning.Defaults;
            if (level == null) return t;
            float distance = new Vector2(level.BallPosition.X, level.BallPosition.Z).Length();
            if (distance > ReferenceDistance)
            {
                float aim = System.Math.Max(MinMaxAimAngleDegrees, t.MaxAimAngleDegrees * ReferenceDistance / distance);
                if (aim < t.MaxAimAngleDegrees)
                {
                    t.AimSensitivity *= aim / t.MaxAimAngleDegrees;
                    t.MaxAimAngleDegrees = aim;
                }
            }
            if (level.Type == SetPieceType.Corner)
            {
                if (t.MaxAimAngleDegrees > CornerMaxAimAngleDegrees)
                {
                    t.AimSensitivity *= CornerMaxAimAngleDegrees / t.MaxAimAngleDegrees;
                    t.MaxAimAngleDegrees = CornerMaxAimAngleDegrees;
                }
                t.MaxSideSpin = CornerMaxSideSpin;
                t.MaxSpinRatio = CornerMaxSpinRatio;
                t.MaxLaunchAngleDegrees = CornerMaxLaunchAngleDegrees;
            }
            return t;
        }

        /// <summary>Sets the mapper and launch model up for <paramref name="level"/> (every tuned field is written, so a
        /// level after a corner gets the defaults back).</summary>
        public static void Configure(SwipeShotMapper mapper, ShotLaunchModel launch, LevelDefinition level) =>
            For(level).ApplyTo(mapper, launch);

        /// <summary>
        /// Copies the level's set piece into <paramref name="config"/>: type, corner side, kick position (on the
        /// ground), wall (<see cref="LevelDefinition.WallPlayers"/>, 0 = none, at most <see cref="FreeKickWall.MaxPlayers"/>),
        /// goalkeeper on/off, skill and reaction. Shot fields (target, speed, spin) are left alone.
        /// </summary>
        public static void ApplySetPiece(SetPieceConfig config, LevelDefinition level)
        {
            if (config == null || level == null) return;
            config.Type = level.Type;
            config.Corner = level.Corner;
            config.KickPosition = new Vector3(level.BallPosition.X, 0f, level.BallPosition.Z);
            int wall = System.Math.Clamp(level.WallPlayers, 0, FreeKickWall.MaxPlayers);
            config.WallEnabled = wall > 0;
            config.WallPlayers = wall;
            config.GoalkeeperEnabled = level.Goalkeeper;
            config.GoalkeeperSkill = System.Math.Clamp(level.KeeperSkill, 0f, 1f);
            config.GoalkeeperReaction = MathF.Max(0f, level.KeeperReaction);
            config.UseCrossTarget = false;
        }

        /// <summary>Sets the wind speed and heading of the level (turbulence and noise settings are kept).</summary>
        public static void ApplyWind(WindSettings wind, LevelDefinition level)
        {
            if (wind == null || level == null) return;
            wind.Speed = MathF.Max(0f, level.WindSpeed);
            wind.DirectionDegrees = level.WindDirectionDegrees;
        }

        /// <summary>Ball centre at kick (ball resting on the ground at <see cref="LevelDefinition.BallPosition"/>).</summary>
        public static Vector3 BallCentre(LevelDefinition level, float ballRadius) =>
            new Vector3(level.BallPosition.X, ballRadius, level.BallPosition.Z);

        /// <summary>
        /// Flies a launch from <paramref name="start"/> with <see cref="BallSimulator.StepState"/> (free flight, a simple
        /// ground bounce / roll, no goal frame, wall or keeper) and returns true with the ball centre where it first
        /// crosses the goal line (z = 0) toward the goal. False if it stops, leaves the modelled pitch or
        /// <paramref name="maxTime"/> runs out first.
        /// </summary>
        public static bool TryGoalLineCrossing(ShotLaunch launch, Vector3 start, BallParams p, PhysicsEnvironment env,
                                               out Vector3 point, float dt = 1f / 120f, float maxTime = 4f)
        {
            point = default;
            p ??= new BallParams();
            env ??= new PhysicsEnvironment();
            var s = new BallState(start) { Velocity = launch.Velocity, AngularVelocity = launch.AngularVelocity };
            float g = MathF.Abs(env.Gravity.Y);
            int steps = (int)MathF.Ceiling(maxTime / dt);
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
                if (ShotOutcomeTracker.TryCrossPlaneZ(prev, s.Position, 0f, out point)) return true;
                if (s.Position.Z > PitchGeometry.ModelledLength + 10f || MathF.Abs(s.Position.X) > PitchGeometry.PitchWidth / 2f + 10f)
                    return false;
            }
            return false;
        }

        /// <summary>True if a goal-line point (ball centre at z = 0) is inside the goal mouth: the whole ball between
        /// the posts and under the bar (uv inside 0..1, see <see cref="GoalZone.ToGoalMouthUv"/>).</summary>
        public static bool InsideGoalMouth(Vector2 uv) => uv.X >= 0f && uv.X <= 1f && uv.Y >= 0f && uv.Y <= 1f;

        /// <summary>
        /// Uniform grid over the intent space reachable with <paramref name="tuning"/>: aim angle in
        /// ±<see cref="ShotTuning.MaxAimAngleDegrees"/> around the ball → goal-centre direction
        /// (<see cref="ShotContext.BehindBall"/>), power 0..1, curve −1..1, lift 0..1. Each intent is launched with a
        /// <see cref="ShotLaunchModel"/> using <paramref name="tuning"/> and flown with <see cref="TryGoalLineCrossing"/>
        /// in the level's wind (turbulence 0), without goalkeeper or wall.
        /// </summary>
        public static ShotSweepResult Sweep(LevelDefinition level, ShotTuning tuning, BallParams ball = null,
                                            int aimSteps = 25, int powerSteps = 7, int curveSteps = 9, int liftSteps = 13,
                                            float dt = 1f / 120f)
        {
            if (level == null) throw new ArgumentNullException(nameof(level));
            ball ??= new BallParams();
            var wind = new WindSettings { Turbulence = 0f };
            ApplyWind(wind, level);
            // With turbulence 0 the noise field is a constant vector (speed × heading); sample it once.
            var env = new PhysicsEnvironment(new SteadyWind(new NoiseWindField(wind).Sample(Vector3.Zero, 0f)));
            var launchModel = new ShotLaunchModel();
            tuning.ApplyTo(null, launchModel);

            Vector3 start = BallCentre(level, ball.Radius);
            ShotContext ctx = ShotContext.BehindBall(start);
            GoalZone zone = level.Target != null ? level.Target.Zone : null;
            float maxAim = tuning.MaxAimAngleDegrees * MathF.PI / 180f;

            var result = new ShotSweepResult();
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
                    if (!TryGoalLineCrossing(launch, start, ball, env, out Vector3 point, dt)) continue;
                    Vector2 uv = GoalZone.ToGoalMouthUv(point, ball.Radius);
                    if (!InsideGoalMouth(uv)) continue;
                    result.Goals++;
                    if (zone == null || zone.Contains(uv)) result.ZoneGoals++;
                }
            }
            return result;
        }

        /// <summary>Constant wind (what <see cref="NoiseWindField"/> gives at turbulence 0), cheap for long sweeps.</summary>
        sealed class SteadyWind : IWindField
        {
            readonly Vector3 _velocity;
            public SteadyWind(Vector3 velocity) { _velocity = velocity; }
            public Vector3 Sample(Vector3 position, float time) => _velocity;
        }

        static float Fraction(int i, int steps) => steps > 1 ? i / (float)(steps - 1) : 0.5f;
    }
}
