using System;
using System.Collections.Generic;
using Fifini.Core.Ball;
using Fifini.Core.Player;
using Fifini.Core.SetPieces;
using Fifini.Runtime.SetPieces;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// The kicker's run-up and kick, driven by the simulation clock through <see cref="PlayerCharacter"/>:
    /// <list type="number">
    /// <item><b>Plan</b> (<see cref="KickApproachPlanner"/>): run-up angle from the requested curve, where the kick clip
    /// must start so its instep reaches the ball, and an arced path from where the player stands to there.</item>
    /// <item><b>Run-up</b>: the jog / diagonal-jog blend plays with root motion; its speed advances the player along
    /// the path (the path decides the direction), so the kick always starts exactly on the planned spot.</item>
    /// <item><b>Kick</b>: the kick clip plays with its own root motion. Foot IK pulls the instep onto the ball around
    /// the contact instant and plants the supporting foot ~25 cm beside the ball.</item>
    /// <item><b>Contact</b>: the clip's <c>OnFootContact</c> animation event (or, if the event is missing, the
    /// profile's contact time) calls the contact callback exactly once — normally the ball's
    /// <see cref="BallComponent.SolveAndKick"/>, which launches it with the solver's velocity and spin. The measured
    /// instep position then refines the clip profile, so the next kick needs less IK.</item>
    /// </list>
    /// Implements C2's <see cref="ISetPieceKicker"/> (priority 10, above the capsule mannequin): the
    /// <see cref="SetPieceDirector"/> places the player, starts the run-up and launches the ball itself from the
    /// contact callback, so this class never kicks the ball when driven by the director.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class KickSequence : MonoBehaviour, ISetPieceKicker
    {
        public enum Phase { Idle, RunUp, Kick, FollowThrough }

        [SerializeField] PlayerCharacter character;
        [SerializeField] BallComponent ball;
        [SerializeField] PlayerKickProfiles profiles;

        [Header("Run-up")]
        [Tooltip("Run-up angle for a shot without curve, degrees.")]
        [SerializeField] float baseAngle = 25f;
        [Tooltip("Extra run-up angle for a fully curled shot, degrees.")]
        [SerializeField] float curveGain = 20f;
        [Tooltip("Side spin (rad/s) that counts as fully curled.")]
        [SerializeField] float referenceSpin = 40f;
        [Tooltip("How much the run-up path turns, degrees.")]
        [SerializeField] float arc = 20f;
        [Tooltip("Run-up length before the kick clip starts, m (penalty / strike / pass).")]
        [SerializeField] Vector3 runUpDistance = new Vector3(2.5f, 4f, 1.2f);
        [Tooltip("Supporting foot beside the ball, m.")]
        [SerializeField] float plantSideOffset = 0.25f;
        [Tooltip("Slowest run-up speed, m/s (if the clip's root motion is slower).")]
        [SerializeField] float minRunSpeed = 1.5f;
        [Tooltip("Largest body turn of the diagonal jog blend (0..1 of the clip's angle).")]
        [SerializeField] float maxDiagonalBlend = 0.5f;

        [Header("Kick")]
        [Tooltip("Half-width of the kicking-foot IK bell around contact, s.")]
        [SerializeField] float kickIkHalfWidth = 0.12f;
        [Tooltip("How much each measured contact refines the clip profile (0 = never, 1 = replace).")]
        [SerializeField] float calibrationRate = 0.7f;
        [Tooltip("Speeds below this (m/s) with Auto style use the side-foot pass.")]
        [SerializeField] float passSpeed = 14f;
        [SerializeField] bool log = true;

        readonly Dictionary<KickStyle, KickClipProfile> _profiles = new Dictionary<KickStyle, KickClipProfile>();
        readonly List<Vector3> _pathPoints = new List<Vector3>();
        readonly List<NVector3> _pathSamples = new List<NVector3>();
        Phase _phase;
        KickStyle _style;
        KickClipProfile _profile;
        KickPlan _plan;
        Vector3 _ball, _target;
        Action _onContact;
        bool _contacted, _calibrate, _kickJustStarted;
        float _s, _kickElapsed, _contactSeconds, _diagonal;
        float _stepDt = 1f / 120f;
        float _runUpTime, _rootMotionTravel;
        bool _rootMotionWarned;

        public PlayerCharacter Character { get => character; set { Unhook(); character = value; Hook(); } }
        public BallComponent Ball { get => ball; set => ball = value; }
        public PlayerKickProfiles Profiles { get => profiles; set { profiles = value; LoadProfiles(); } }

        /// <summary>Higher than C2's placeholder kicker (0).</summary>
        public int Priority => 10;

        /// <summary>True from <see cref="BeginRunUp(Vector3, Vector3, Action)"/> until the follow-through ends.</summary>
        public bool IsBusy => _phase != Phase.Idle;

        public Phase CurrentPhase => _phase;
        public KickPlan CurrentPlan => _plan;
        public KickStyle CurrentStyle => _style;

        /// <summary>Raised at foot contact (after the contact callback).</summary>
        public event Action Contact;

        /// <summary>The runtime (calibrated) profile of a style.</summary>
        public KickClipProfile ProfileFor(KickStyle style)
        {
            if (_profiles.Count == 0) LoadProfiles();
            return _profiles[Resolve(style, 25f)];
        }

        void Awake()
        {
            if (character == null) character = GetComponent<PlayerCharacter>();
            LoadProfiles();
        }

        void OnEnable() => Hook();

        void OnDisable()
        {
            Cancel();
            Unhook();
        }

        void Hook()
        {
            if (character == null || !isActiveAndEnabled) return;
            Unhook();
            character.Animated += OnAnimated;
            character.AfterIk += OnAfterIk;
            character.FootContact += OnFootContact;
            character.RootMotionOverride = HandleRootMotion;
        }

        void Unhook()
        {
            if (character == null) return;
            character.Animated -= OnAnimated;
            character.AfterIk -= OnAfterIk;
            character.FootContact -= OnFootContact;
            if (character.RootMotionOverride == HandleRootMotion) character.RootMotionOverride = null;
        }

        void LoadProfiles()
        {
            _profiles.Clear();
            foreach (KickStyle s in new[] { KickStyle.Penalty, KickStyle.InstepStrike, KickStyle.SidePass })
                _profiles[s] = profiles != null ? profiles.For(s).ToCore() : PlayerKickProfiles.DefaultProfile(s);
        }

        KickApproachSettings Settings(KickStyle style) => new KickApproachSettings
        {
            BaseAngleDegrees = baseAngle,
            CurveGainDegrees = curveGain,
            ReferenceSpin = referenceSpin,
            ArcDegrees = arc,
            RunUpDistance = style == KickStyle.Penalty ? runUpDistance.x
                          : style == KickStyle.SidePass ? runUpDistance.z : runUpDistance.y,
            PlantSideOffset = plantSideOffset,
        };

        KickStyle Resolve(KickStyle style, float speed)
        {
            if (style != KickStyle.Auto) return style;
            var settings = character != null ? character.Settings : null;
            if (settings != null && settings.SetPiece.Type == SetPieceType.Penalty) return KickStyle.Penalty;
            return speed < passSpeed ? KickStyle.SidePass : KickStyle.InstepStrike;
        }

        // ---------------- ISetPieceKicker-shaped API ----------------

        /// <summary>Stand still, ready, at a pose (cancels any run-up).</summary>
        public void ResetTo(Vector3 position, Quaternion rotation)
        {
            Cancel();
            if (character == null) return;
            character.Teleport(position, rotation);
            character.Play(PlayerAnimatorIds.Idle);
        }

        /// <summary>
        /// C2 signature: run up to the ball and kick toward the target; <paramref name="onContact"/> is called once,
        /// when the foot meets the ball. Curve and style come from <c>SimSettings.SetPiece</c>.
        /// </summary>
        public void BeginRunUp(Vector3 ballPosition, Vector3 target, Action onContact)
        {
            var settings = character != null ? character.Settings : null;
            float spin = settings != null ? settings.SetPiece.SideSpin : 0f;
            float speed = settings != null ? settings.SetPiece.Speed : 25f;
            BeginRunUp(ballPosition, target, spin, Resolve(KickStyle.Auto, speed), onContact);
        }

        /// <summary>Run up and kick with an explicit curve (side spin, rad/s) and kick style.</summary>
        public void BeginRunUp(Vector3 ballPosition, Vector3 target, float sideSpin, KickStyle style, Action onContact)
        {
            if (character == null)
            {
                onContact?.Invoke();
                return;
            }
            if (_profiles.Count == 0) LoadProfiles();
            Cancel();
            _style = Resolve(style, 25f);
            _profile = _profiles[_style];
            _ball = ballPosition;
            _target = target;
            _onContact = onContact;
            _plan = KickApproachPlanner.Plan(ballPosition.ToNumerics(), target.ToNumerics(), sideSpin, _profile,
                                             Settings(_style), transform.position.ToNumerics(),
                                             transform.forward.ToNumerics());
            _diagonal = Mathf.Clamp(_plan.ApproachAngleDegrees / 90f, 0f, maxDiagonalBlend);
            _pathPoints.Clear();
            _pathSamples.Clear();
            _plan.Path.Sample(_pathSamples, 32);
            foreach (var p in _pathSamples) _pathPoints.Add(p.ToUnity());

            if (log)
                Debug.Log($"[FiFini] Kick: {_style}, approach {_plan.ApproachAngleDegrees:F0}° (spin {sideSpin:F0} rad/s), " +
                          $"run-up {_plan.Path.Length:F2} m, contact {_profile.ContactSeconds:F2} s into the clip " +
                          $"({(profiles != null && profiles.For(_style).detected ? "detected" : "default")} timing)", this);

            if (_plan.Path.Length < 0.3f) StartKick();
            else
            {
                _phase = Phase.RunUp;
                _s = 0f;
                _runUpTime = 0f;
                _rootMotionTravel = 0f;
                character.Play(PlayerAnimatorIds.RunUp);
                character.SetBool(PlayerAnimatorIds.RunningHash, true);
                character.SetFloat(PlayerAnimatorIds.RunAngleHash, _diagonal);
            }
        }

        /// <summary>Abort without calling the contact callback.</summary>
        public void Cancel()
        {
            _phase = Phase.Idle;
            _onContact = null;
            _calibrate = false;
            if (character == null) return;
            if (character.FootIk != null) character.FootIk.ClearGoals();
            character.SetBool(PlayerAnimatorIds.RunningHash, false);
            character.ResetTrigger(PlayerAnimatorIds.KickHash);
        }

        // ---------------- ISetPieceKicker (C2's set-piece director) ----------------

        void ISetPieceKicker.ResetTo(SetPiecePose pose) => ResetTo(pose.Position, pose.Rotation);

        /// <summary>Callback-only: the director solves and launches the ball when <paramref name="onContact"/> runs.</summary>
        void ISetPieceKicker.BeginRunUp(SetPieceKick kick, Action onContact) =>
            BeginRunUp(kick.BallPosition, kick.Target, kick.SideSpin, StyleFor(kick), onContact);

        /// <summary>Penalty clip for penalties; side-foot pass for slow kicks; instep strike otherwise (driven or chipped).</summary>
        public KickStyle StyleFor(SetPieceKick kick)
        {
            if (kick.Type == SetPieceType.Penalty) return KickStyle.Penalty;
            return kick.Speed < passSpeed ? KickStyle.SidePass : KickStyle.InstepStrike;
        }

        // ---------------- standalone helpers (until C2's director drives the kicker) ----------------

        /// <summary>Plans a kick and puts the player at the start of its run-up, facing along it.</summary>
        public KickPlan PlaceForShot(Vector3 ballPosition, Vector3 target, float sideSpin, KickStyle style)
        {
            if (_profiles.Count == 0) LoadProfiles();
            var resolved = Resolve(style, 25f);
            var plan = KickApproachPlanner.Plan(ballPosition.ToNumerics(), target.ToNumerics(), sideSpin,
                                                _profiles[resolved], Settings(resolved));
            ResetTo(plan.ApproachStart.ToUnity(), Quaternion.Euler(0f, plan.ApproachStartYaw * Mathf.Rad2Deg, 0f));
            return plan;
        }

        /// <summary>
        /// Runs up and kicks the ball: at contact the ball gets the shot solver's velocity and spin for
        /// <paramref name="request"/> (Start = zero kicks from where the ball is).
        /// </summary>
        public void PlayShot(ShotRequest request, KickStyle style, Action<ShotSolution> onKicked = null)
        {
            if (ball == null)
            {
                Debug.LogWarning("[FiFini] KickSequence has no ball.", this);
                return;
            }
            Vector3 ballPos = request.Start == NVector3.Zero ? ball.Simulator.State.Position.ToUnity() : request.Start.ToUnity();
            BeginRunUp(ballPos, request.Target.ToUnity(), request.SideSpin, Resolve(style, request.Speed), () =>
            {
                request.Start = ball.Simulator.State.Position;
                var solution = ball.SolveAndKick(request);
                onKicked?.Invoke(solution);
            });
        }

        // ---------------- per-step logic ----------------

        bool HandleRootMotion(Vector3 deltaPosition, Quaternion deltaRotation, float dt)
        {
            _stepDt = dt;
            switch (_phase)
            {
                case Phase.RunUp:
                {
                    Vector3 flat = new Vector3(deltaPosition.x, 0f, deltaPosition.z);
                    WarnIfNoRootMotion(flat.magnitude, dt);
                    float speed = Mathf.Max(minRunSpeed, flat.magnitude / Mathf.Max(1e-5f, dt));
                    _s += speed * dt;
                    var path = _plan.Path;
                    float remaining = path.Length - _s;
                    if (remaining <= 1e-4f)
                    {
                        StartKick();
                        return true;
                    }
                    Vector3 pos = path.PointAt(_s).ToUnity();
                    Vector3 tangent = path.TangentAt(_s).ToUnity();
                    // Diagonal jog: the body faces more toward the goal than the path; straightens near the ball.
                    float blend = _diagonal * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 2.5f, remaining));
                    character.SetFloat(PlayerAnimatorIds.RunAngleHash, blend);
                    float diagonalAngle = profiles != null ? profiles.diagonalAngle : 45f;
                    float yaw = Mathf.Atan2(tangent.x, tangent.z) * Mathf.Rad2Deg - _profile.FootSign * blend * diagonalAngle;
                    transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                    return true;
                }
                case Phase.Kick:
                case Phase.FollowThrough:
                {
                    deltaPosition.y = 0f;
                    transform.position += deltaPosition;
                    transform.rotation = PlayerCharacter.YawOnly(deltaRotation) * transform.rotation;
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>Manual Animator updates that produce no root motion mean the clock-driven mode is not working here.</summary>
        void WarnIfNoRootMotion(float travel, float dt)
        {
            _runUpTime += dt;
            _rootMotionTravel += travel;
            if (_rootMotionWarned || !character.DriveFromSimClock || _runUpTime < 0.5f || _rootMotionTravel > 0.01f) return;
            _rootMotionWarned = true;
            Debug.LogWarning("[FiFini] The run-up got no root motion from the Animator in 0.5 s (manual Animator.Update " +
                             "while the Animator is disabled). The player is moved at the minimum run speed; if it also " +
                             "does not animate, untick 'Drive From Sim Clock' on PlayerCharacter.", this);
        }

        void StartKick()
        {
            _phase = Phase.Kick;
            _kickElapsed = 0f;
            _kickJustStarted = true; // the trigger takes effect in the next animator update
            _contacted = false;
            _contactSeconds = _profile.ContactSeconds;
            character.Teleport(_plan.KickStartPosition.ToUnity(), Quaternion.Euler(0f, _plan.KickStartYaw * Mathf.Rad2Deg, 0f));
            character.SetBool(PlayerAnimatorIds.RunningHash, false);
            character.SetInteger(PlayerAnimatorIds.KickTypeHash, PlayerAnimatorIds.KickTypeFor(_style));
            character.SetTrigger(PlayerAnimatorIds.KickHash);
        }

        void OnAnimated(float dt)
        {
            if (_phase == Phase.RunUp && OverlaysOn()) DebugLines.Polyline(_pathPoints, new Color(1f, 0.9f, 0.2f));
            if (_phase != Phase.Kick && _phase != Phase.FollowThrough) return;
            if (_kickJustStarted) _kickJustStarted = false;
            else _kickElapsed += dt;

            var ik = character.FootIk;
            if (ik != null)
            {
                bool right = _profile.RightFooted;
                float kickW = KickTiming.Bell(_kickElapsed, _contactSeconds, kickIkHalfWidth);
                ik.SetKickGoal(right, _plan.ContactPoint.ToUnity(), kickW);
                float plantDown = _contactSeconds - _profile.PlantLeadTime;
                float plantW = KickTiming.Window(_kickElapsed, plantDown - 0.08f, plantDown, _contactSeconds + 0.05f,
                                                 _contactSeconds + 0.2f);
                ik.SetPlantGoal(!right, _plan.PlantPoint.ToUnity(), plantW);
            }

            // Fallback when the clip has no contact event (assets not rebuilt yet): use the profile's contact time.
            if (_phase == Phase.Kick && !_contacted && _kickElapsed >= _contactSeconds + 1.5f * Mathf.Max(dt, _stepDt))
                DoContact("timer");

            if (_phase == Phase.FollowThrough && _kickElapsed >= _profile.Duration * 0.95f)
            {
                _phase = Phase.Idle;
                if (ik != null) ik.ClearGoals();
            }
        }

        void OnFootContact()
        {
            // Ignore events of other clips or before the swing (e.g. a transition that started late).
            if (_phase != Phase.Kick || _contacted || _kickElapsed < _contactSeconds * 0.5f) return;
            DoContact("event");
        }

        void DoContact(string source)
        {
            _contacted = true;
            _calibrate = true;
            _phase = Phase.FollowThrough;
            var callback = _onContact;
            _onContact = null;
            if (log)
            {
                float error = character.FootIk != null
                    ? Vector3.Distance(character.FootIk.Instep(_profile.RightFooted), _plan.ContactPoint.ToUnity())
                    : 0f;
                Debug.Log($"[FiFini] Foot contact ({source}) at {_kickElapsed:F3} s into the kick " +
                          $"(profile {_contactSeconds:F3} s); instep {error * 100f:F1} cm from the ball's back", this);
            }
            callback?.Invoke();
            Contact?.Invoke();
        }

        void OnAfterIk()
        {
            if (!_calibrate || character.FootIk == null) return;
            _calibrate = false;
            // Where the animation (before IK) put the instep, in the kick clip's frame → better plans next time.
            Vector3 measured = character.FootIk.InstepBeforeIk(_profile.RightFooted);
            var clip = _plan.WorldToClip(measured.ToNumerics());
            if (_profile.Calibrate(clip, calibrationRate) && log)
                Debug.Log($"[FiFini] {_profile.Name}: contact point calibrated to {_profile.ContactPoint.ToUnity():F3}", this);
        }

        static bool OverlaysOn()
        {
            var host = SimulationHost.Instance;
            return host != null && host.Settings != null && host.Settings.Has(Fifini.Core.Settings.DebugOverlays.Skeleton);
        }
    }
}
