using System;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;
using Fifini.Core.Wind;

namespace Fifini.Core.Game
{
    /// <summary>A shot that follows a drawn line (<see cref="DrawnShotSolver.Solve"/>).</summary>
    public struct DrawnShot
    {
        public ShotLaunch Launch;
        /// <summary>The same shot as an intent (direction, power, curve, lift), for logs and UI.</summary>
        public ShotIntent Intent;
        /// <summary>Where the end of the line points: the ball centre should pass here.</summary>
        public Vector3 Target;
        /// <summary>The solved flight passes within <see cref="DrawnShotSolver.ReachTolerance"/> of <see cref="Target"/>.</summary>
        public bool Reached;
        /// <summary>Bend of the drawn line and of the ball's path on screen (<see cref="SwipeShotMapper.SignedBulge"/>,
        /// the path's own gravity sag removed). They differ when the line asks for more spin than a kick can give.</summary>
        public float DrawnBulge, FlightBulge;
    }

    /// <summary>
    /// Makes the ball follow the line the player draws, as seen by the aim camera.
    /// <list type="number">
    /// <item><b>Where</b>: the ray through the end of the line hits the goal plane (<see cref="TargetPoint"/>). A line
    /// that stops on the grass before the goal is extended along the ground, so it gives a low shot that way.</item>
    /// <item><b>How hard</b>: the power of <see cref="SwipeShotMapper"/> (length and speed of the drag). If that is too
    /// slow to get there, the speed is raised just enough.</item>
    /// <item><b>Bend</b>: the side spin for which the ball's path on screen bulges as much as the line, limited by
    /// <see cref="MaxSideSpin"/> and <see cref="MaxSpinRatio"/>; a strong bend also takes some speed off. The end point does not move: <see cref="ShootingShotSolver"/> re-aims for the spin.</item>
    /// </list>
    /// Wind is only partly compensated (<see cref="WindCompensation"/>), so the player still has to allow for it.
    /// Engine independent and deterministic.
    /// </summary>
    public sealed class DrawnShotSolver
    {
        /// <summary>Share of the mean wind the aim corrects for (0 = the wind moves the ball off the line, 1 = not at all).</summary>
        public float WindCompensation = 0.5f;

        /// <summary>Bends below this (sagitta / chord) count as a straight line (hand jitter).</summary>
        public float StraightBulge = 0.015f;

        /// <summary>Spin limits of a drawn shot (the launch model's own limits apply if they are higher): strong curlers,
        /// so the ball can keep up with a bent line.</summary>
        public float MaxSideSpin = 100f, MaxTopSpin = 35f, MaxSpinRatio = 0.6f;

        /// <summary>A bend that needs more spin than that is hit softer (the same spin bends a slower ball more), down to
        /// this share of the drawn speed.</summary>
        public float CurlSpeedShare = 0.75f;

        /// <summary>Highest launch, rad.</summary>
        public float MaxElevation = 0.8f;

        /// <summary>Limits of the target: height and distance to the side of the goal centre, m.</summary>
        public float MaxTargetHeight = 6f, MaxTargetSide = 15f;

        /// <summary>Corners only: from the flag the goal mouth is a sliver, so a line that ends in the goal as seen on screen
        /// (mouth or side of the net) may be shifted by up to this much (m, ~25 pixels) if that makes the ball go in.</summary>
        public float CornerAssist = 0.75f;

        /// <summary>Miss accepted as "the shot gets there", m.</summary>
        public float ReachTolerance = 0.1f;

        /// <summary>Speed added per try when the ball does not get there, m/s.</summary>
        public float SpeedStep = 2f;

        /// <summary>Below this |Z| of the ball → goal direction (corners) the goal plane is seen edge-on, and the target is
        /// taken on the plane through the goal centre that faces the ball instead.</summary>
        public const float EdgeOnLimit = 0.35f;

        readonly ShootingShotSolver _solver = new ShootingShotSolver();

        /// <summary>Horizontal unit normal (pointing away from the ball) of the plane through the goal centre on which the
        /// end of the line is placed: the goal line, or for corners the plane facing the ball.</summary>
        public static Vector3 TargetPlaneNormal(Vector3 ball)
        {
            Vector3 axis = GameCameraFraming.AimAxis(ball);
            return axis.Z < -EdgeOnLimit ? -Vector3.UnitZ : axis;
        }

        /// <summary>
        /// The point on the target plane (<see cref="TargetPlaneNormal"/>) that the screen point <paramref name="screen"/>
        /// (÷ screen height, origin bottom-left, as <see cref="SwipeSample.Screen"/>) shows.
        /// </summary>
        public Vector3 TargetPoint(Vector2 screen, GameCameraPose camera, float aspect, Vector3 ball, float ballRadius = 0.11f)
        {
            Vector3 n = TargetPlaneNormal(ball);
            Vector3 axis = GameCameraFraming.AimAxis(ball);
            Vector3 lateral = new Vector3(n.Z, 0f, -n.X);

            Vector3 f = Vector3.Normalize(camera.Forward);
            Vector3 right = Vector3.Cross(Vector3.UnitY, f);
            right = right.LengthSquared() > 1e-10f ? Vector3.Normalize(right) : lateral;
            Vector3 up = Vector3.Cross(f, right);
            float tan = MathF.Tan(camera.VerticalFov * (MathF.PI / 360f));
            Vector3 ray = f + right * ((2f * screen.X - aspect) * tan) + up * ((2f * screen.Y - 1f) * tan);

            float low = ballRadius + 0.02f;
            float toPlane = Vector3.Dot(ray, n) > 1e-5f ? -Vector3.Dot(camera.Position, n) / Vector3.Dot(ray, n) : float.PositiveInfinity;
            float toGround = ray.Y < -1e-6f ? (low - camera.Position.Y) / ray.Y : float.PositiveInfinity;

            Vector3 point;
            if (toPlane > 0f && toPlane <= toGround && float.IsFinite(toPlane)) point = camera.Position + ray * toPlane;
            else
            {
                // On the grass (or beside the plane): go on in that direction along the ground.
                Vector3 dir = toGround > 0f && float.IsFinite(toGround) ? camera.Position + ray * toGround - ball : ray;
                dir.Y = 0f;
                float forward = Vector3.Dot(dir, n);
                if (!(forward > 0.2f * dir.Length())) point = LimitSide(dir, axis, n, ball);   // backwards / sideways
                else point = ball + dir * (-Vector3.Dot(ball, n) / forward);
                point.Y = low;
            }

            float side = System.Math.Clamp(Vector3.Dot(point, lateral), -MaxTargetSide, MaxTargetSide);
            float height = System.Math.Clamp(point.Y, low, MathF.Max(low, MaxTargetHeight));
            if (!float.IsFinite(side)) side = 0f;
            if (!float.IsFinite(height)) height = low;
            return lateral * side + Vector3.UnitY * height;
        }

        /// <summary>Shot for <paramref name="swipe"/> drawn over the picture of <paramref name="camera"/>.</summary>
        /// <param name="aspect">Screen width / height.</param>
        /// <param name="ball">Ball centre at the kick.</param>
        /// <param name="mapper">Gives the power. Null = defaults.</param>
        /// <param name="model">Speed and spin limits. Null = defaults.</param>
        /// <param name="wind">Mean wind velocity, m/s.</param>
        public DrawnShot Solve(ShotSwipe swipe, GameCameraPose camera, float aspect, Vector3 ball,
                               SwipeShotMapper mapper = null, ShotLaunchModel model = null, BallParams p = null,
                               Vector3 wind = default)
        {
            mapper ??= new SwipeShotMapper();
            model ??= new ShotLaunchModel();
            p ??= new BallParams();
            ShotContext context = ShotContext.BehindBall(ball);
            float power = mapper.Map(swipe, context).Power;
            var shot = new DrawnShot
            {
                Target = swipe != null && swipe.Count > 0
                    ? TargetPoint(swipe.Samples[swipe.Count - 1].Screen, camera, aspect, ball, p.Radius)
                    : new Vector3(0f, p.Radius, 0f),
                DrawnBulge = SwipeShotMapper.SignedBulge(swipe),
            };
            if (MathF.Abs(shot.DrawnBulge) < StraightBulge) shot.DrawnBulge = 0f;

            var env = new PhysicsEnvironment(new ConstantWind(wind * System.Math.Clamp(WindCompensation, 0f, 1f)));
            _solver.MinElevation = 0f;
            _solver.MaxElevation = MaxElevation;

            // Speed: as drawn, or just fast enough to get there.
            float speed = model.SpeedFor(power), maxSpeed = MathF.Max(speed, model.SpeedFor(1f));
            float maxSide = MathF.Max(model.MaxSideSpin, MaxSideSpin);
            float top = MathF.Max(model.MaxTopSpin, MaxTopSpin) * System.Math.Clamp(shot.Target.Y / PitchGeometry.GoalHeight, 0f, 1f);
            ShotSolution best = Aim(ball, shot.Target, speed, 0f, top, p, env);
            while (best.MissDistance > ReachTolerance && speed < maxSpeed - 1e-3f)
            {
                speed = MathF.Min(maxSpeed, speed + MathF.Max(0.5f, SpeedStep));
                best = Aim(ball, shot.Target, speed, 0f, top, p, env);
            }

            // Bend: side spin whose on-screen bulge matches the line. The bulge grows with the spin, so bracket and halve.
            float spin = 0f;
            if (shot.DrawnBulge != 0f)
            {
                float rest = FlightBulge(best, ball, shot.Target, camera, aspect, p, env);
                float sign = MathF.Sign(shot.DrawnBulge), want = MathF.Abs(shot.DrawnBulge);
                float Bend(ShotSolution s) => sign * (FlightBulge(s, ball, shot.Target, camera, aspect, p, env) - rest);

                float SpinLimit(float v)
                {
                    float maxOmega = MathF.Max(model.MaxSpinRatio, MaxSpinRatio) * v / MathF.Max(p.Radius, 1e-3f);
                    return MathF.Min(maxSide, MathF.Sqrt(MathF.Max(0f, maxOmega * maxOmega - top * top)));
                }

                float limit = SpinLimit(speed);
                ShotSolution full = Aim(ball, shot.Target, speed, sign * limit, top, p, env);
                float bend = Bend(full);
                float slowest = MathF.Max(model.SpeedFor(0f), speed * CurlSpeedShare);
                while (bend < want && full.MissDistance <= ReachTolerance && speed > slowest + 1e-3f)
                {
                    float slower = MathF.Max(slowest, speed * 0.92f), slowLimit = SpinLimit(slower);
                    ShotSolution flat = Aim(ball, shot.Target, slower, 0f, top, p, env);
                    ShotSolution s = Aim(ball, shot.Target, slower, sign * slowLimit, top, p, env);
                    if (flat.MissDistance > ReachTolerance || s.MissDistance > ReachTolerance) break;
                    speed = slower; limit = slowLimit; best = flat; full = s;
                    rest = FlightBulge(flat, ball, shot.Target, camera, aspect, p, env);
                    bend = Bend(full);
                }
                if (full.MissDistance <= ReachTolerance && bend <= want)
                {
                    best = full; spin = limit; shot.FlightBulge = sign * bend;   // as much as a kick can bend it
                }
                else
                {
                    float lo = 0f, hi = limit;
                    for (int i = 0; i < 8; i++)
                    {
                        float mid = 0.5f * (lo + hi);
                        ShotSolution s = Aim(ball, shot.Target, speed, sign * mid, top, p, env);
                        if (s.MissDistance > ReachTolerance && s.MissDistance > best.MissDistance) { hi = mid; continue; }
                        bend = Bend(s);
                        best = s; spin = mid; shot.FlightBulge = sign * bend;
                        if (MathF.Abs(bend - want) < 0.03f * want) break;
                        if (bend > want) hi = mid; else lo = mid;
                    }
                }
                spin *= sign;
            }
            best = AssistCorner(best, ball, shot.Target, speed, spin, top, p, env);

            shot.Launch = new ShotLaunch { Velocity = best.Velocity, AngularVelocity = best.AngularVelocity };
            shot.Reached = best.MissDistance <= ReachTolerance;
            float elevation = MathF.Asin(System.Math.Clamp(best.Velocity.Y / MathF.Max(1e-3f, best.Velocity.Length()), -1f, 1f));
            float maxAngle = MathF.Max(1f, model.MaxLaunchAngleDegrees) * MathF.PI / 180f;
            shot.Intent = new ShotIntent
            {
                Direction = new Vector3(best.Velocity.X, 0f, best.Velocity.Z),
                Power = power,
                Curve = maxSide > 0f ? spin / maxSide : 0f,
                Lift = elevation / maxAngle,
            }.Clamped(context.AimForward);
            return shot;
        }

        ShotSolution Aim(Vector3 ball, Vector3 target, float speed, float side, float top, BallParams p, PhysicsEnvironment env) =>
            _solver.Solve(new ShotRequest
            {
                Start = ball, Target = target, Speed = speed, SideSpin = side, TopSpin = top,
                PlaneNormal = TargetPlaneNormal(ball),
            }, p, env);

        /// <summary>See <see cref="CornerAssist"/>. Returns <paramref name="s"/> unchanged for other set pieces, for lines that
        /// do not end in the goal and for shots that already go in (or can't).</summary>
        ShotSolution AssistCorner(ShotSolution s, Vector3 ball, Vector3 target, float speed, float spin, float top,
                                  BallParams p, PhysicsEnvironment env)
        {
            Vector3 n = TargetPlaneNormal(ball);
            if (!(CornerAssist > 0f) || n.Z < -EdgeOnLimit || target.Y > PitchGeometry.GoalHeight
                || target.Z > 0.3f || target.Z < -PitchGeometry.GoalDepthBottom - 0.2f) return s;
            if (GoesIn(s, ball, p, env)) return s;
            Vector3 into = new Vector3(n.Z, 0f, -n.X);
            for (int i = 1; i <= 5; i++)
                for (int side = -1; side <= 1; side += 2)
                {
                    ShotSolution t = Aim(ball, target + into * (side * CornerAssist * i / 5f), speed, spin, top, p, env);
                    if (t.MissDistance <= ReachTolerance && GoesIn(t, ball, p, env)) return t;
                }
            return s;
        }

        static bool GoesIn(ShotSolution s, Vector3 ball, BallParams p, PhysicsEnvironment env) =>
            LevelShotTuning.TryGoalLineCrossing(new ShotLaunch { Velocity = s.Velocity, AngularVelocity = s.AngularVelocity },
                                                ball, p, env, out Vector3 point)
            && LevelShotTuning.InsideGoalMouth(GoalZone.ToGoalMouthUv(point, p.Radius));

        /// <summary>Bend of the ball's path on the camera's picture, from the kick to the target plane.</summary>
        static float FlightBulge(ShotSolution s, Vector3 ball, Vector3 target, GameCameraPose camera, float aspect,
                                 BallParams p, PhysicsEnvironment env)
        {
            const float dt = 1f / 120f;
            Vector3 n = TargetPlaneNormal(ball);
            var state = new BallState(ball) { Velocity = s.Velocity, AngularVelocity = s.AngularVelocity };
            var path = new ShotSwipe();
            AddScreenPoint(path, camera, ball, aspect, 0f);
            for (int i = 0; i < 480; i++)
            {
                BallSimulator.StepState(ref state, dt, i * dt, p, env, out _);
                AddScreenPoint(path, camera, state.Position, aspect, (i + 1) * dt);
                if (Vector3.Dot(state.Position - target, n) >= 0f) break;
            }
            return SwipeShotMapper.SignedBulge(path);
        }

        static void AddScreenPoint(ShotSwipe path, GameCameraPose camera, Vector3 point, float aspect, float time)
        {
            Vector3 v = GameCameraFraming.ViewportPoint(camera, point, aspect);
            if (v.Z > 0f) path.Add(new SwipeSample(new Vector2(v.X * aspect, v.Y), time));
        }

        /// <summary>A line drawn back or sideways: the most sideways shot that still goes to the plane.</summary>
        Vector3 LimitSide(Vector3 dir, Vector3 axis, Vector3 n, Vector3 ball)
        {
            Vector3 lateral = new Vector3(n.Z, 0f, -n.X);
            float side = Vector3.Dot(dir, lateral);
            if (!(dir.LengthSquared() > 1e-6f)) return ball + axis * (-Vector3.Dot(ball, n) / MathF.Max(0.1f, Vector3.Dot(axis, n)));
            return lateral * (side >= 0f ? MaxTargetSide : -MaxTargetSide);
        }

        sealed class ConstantWind : IWindField
        {
            readonly Vector3 _velocity;
            public ConstantWind(Vector3 velocity) { _velocity = velocity; }
            public Vector3 Sample(Vector3 position, float time) => _velocity;
        }
    }
}
