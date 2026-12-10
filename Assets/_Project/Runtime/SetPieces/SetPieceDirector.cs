using System.Collections.Generic;
using Fifini.Core.Ball;
using Fifini.Core.Diagnostics;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Fifini.Core.Time;
using Fifini.Runtime.Diagnostics;
using Fifini.Runtime.Replay;
using Fifini.Runtime.Stadium;
using Fifini.Runtime.UI;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>
    /// Plays corners, penalties and free kicks configured in <c>SimSettings.SetPiece</c>.
    /// Owns the <see cref="SetPieceSequence"/> (registered with the simulation clock), the free-kick wall capsules
    /// (<see cref="FreeKickWall"/>, added to the ball's obstacles), the <see cref="GoalkeeperBrain"/> and the
    /// <see cref="ShotOutcomeTracker"/>; drives whatever <see cref="ISetPieceKicker"/>, <see cref="ISetPieceKeeper"/> and
    /// <see cref="ISetPieceWallVisual"/> are in the scene (highest priority wins, C2's capsules are the fallback).
    ///
    /// Controls (also the UI's Place / Pick target / Kick buttons through <see cref="SetPieceUIHooks"/>):
    /// P place the ball (left click on the pitch; the legal zone is highlighted), G pick the target (left click in the
    /// goal mouth: 3 × 3 grid, Shift = exact point; for a corner, a click in the box sets a cross target), X kick,
    /// V driven / chipped, ↑/↓ power, ←/→ curve, Esc cancels the current mode.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SetPieceDirector : MonoBehaviour
    {
        public enum InputMode { None, Placing, Targeting }

        [SerializeField] BallComponent ball;
        [Tooltip("Seed of the goalkeeper's save roll (combined with the kick number).")]
        [SerializeField] int seed = 1234;
        [SerializeField] bool keyboardShortcuts = true;
        [SerializeField] bool showStatus = true;
        [Tooltip("Distance behind the ball where the kicker waits, m.")]
        [SerializeField] float runUpDistance = 2.6f;
        [Tooltip("Sideways offset of the run-up (angled approach), m.")]
        [SerializeField] float runUpSideOffset = 1.0f;
        [Tooltip("Enter the replay automatically when the result is in.")]
        [SerializeField] bool autoReplay = true;
        [Tooltip("Camera (CameraRig name) for penalties / for corners and free kicks during the run-up.")]
        [SerializeField] string penaltyCamera = "Behind goal";
        [SerializeField] string defaultCamera = "Broadcast";

        static readonly Color LegalColor = new Color(0.25f, 1f, 0.45f);
        static readonly Color IndirectColor = new Color(1f, 0.6f, 0.15f);
        static readonly Color HoverColor = new Color(1f, 1f, 0.3f);
        static readonly Color TargetColor = new Color(1f, 0.25f, 0.25f);
        static readonly Color GridColor = new Color(1f, 1f, 1f, 0.5f);

        readonly SetPieceSequence _sequence = new SetPieceSequence();
        readonly FreeKickWall _wall = new FreeKickWall();
        readonly GoalkeeperBrain _brain = new GoalkeeperBrain();
        readonly ShotOutcomeTracker _tracker = new ShotOutcomeTracker();
        readonly List<Vector3> _scratch = new List<Vector3>();
        readonly List<Vector3> _feet = new List<Vector3>();

        SimulationHost _host;
        bool _registered;
        BallSimulator _hookedBall;
        ReplayController _replay;
        float _nextReplayScan;
        ISetPieceKicker _kicker;
        ISetPieceKeeper _keeper;
        ISetPieceWallVisual _wallVisual;
        float _nextActorScan;

        ShotRequest _request;
        KeeperDecision _decision;
        bool _keeperActive, _parryPending;
        float _jumpStart = float.NaN;
        int _kickCount;
        NVector3 _prevBall;
        SetPieceType _lastType;
        CornerSide _lastCorner;
        bool _haveLast;
        Vector3? _hover;
        string _status = "";

        public InputMode Mode { get; private set; }
        public SetPieceSequence Sequence => _sequence;
        public FreeKickWall Wall => _wall;
        public GoalkeeperBrain Brain => _brain;
        public KeeperDecision LastKeeperDecision => _decision;
        public ShotOutcome LastOutcome => _sequence.Outcome;
        public ISetPieceKicker Kicker => _kicker;
        public ISetPieceKeeper Keeper => _keeper;

        /// <summary>The director of the scene (null before its OnEnable).</summary>
        public static SetPieceDirector Instance { get; private set; }

        /// <summary>Transform of the kicker actually in use (C1's player if present, else the placeholder), e.g. for
        /// the focus cameras (C3). Null if there is no kicker.</summary>
        public Transform KickerTransform => Alive(_kicker) && _kicker is Component c ? c.transform : null;

        /// <summary>Transform of the goalkeeper in use, or null.</summary>
        public Transform KeeperTransform => Alive(_keeper) && _keeper is Component c ? c.transform : null;

        public BallComponent Ball { get => ball; set => ball = value; }

        SimSettings Settings => _host != null ? _host.Settings : null;
        SetPieceConfig Config => Settings != null ? Settings.SetPiece : null;
        float Now => _host != null && _host.Clock != null ? _host.Clock.Time : 0f;
        float BallRadius => ball != null ? ball.Simulator.Params.Radius : 0.11f;

        // ======================================================================================================
        // Lifecycle

        void Awake()
        {
            _sequence.TimeoutOutcome = () => _tracker.Finish();
            _sequence.RunUpStarted += OnRunUp;
            _sequence.ContactReached += OnContact;
            _sequence.ResultReached += OnResult;
            _sequence.ReplayStarted += OnReplay;
            _sequence.SetupStarted += _ => ReadyActors();
        }

        void OnEnable()
        {
            SetPieceUIHooks.PlacementRequested += OnPlacementRequested;
            SetPieceUIHooks.TargetPickRequested += OnTargetRequested;
            SetPieceUIHooks.KickRequested += Kick;
            if (Instance == null) Instance = this;
            TryRegister();
            HookReplay();
        }

        void OnDisable()
        {
            SetPieceUIHooks.PlacementRequested -= OnPlacementRequested;
            SetPieceUIHooks.TargetPickRequested -= OnTargetRequested;
            SetPieceUIHooks.KickRequested -= Kick;
            if (_registered && _host != null)
            {
                _host.Unregister(_sequence);
                if (_host.Clock != null) _host.Clock.AfterStep -= OnAfterStep;
            }
            _registered = false;
            if (_replay != null) _replay.ReplayStateChanged -= OnReplayStateChanged;
            _replay = null;
            if (Instance == this) Instance = null;
            UnhookBall();
            _wall.Detach();
        }

        void TryRegister()
        {
            if (_registered) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return;   // host not awake yet: retried in Update
            _host.Register(_sequence);
            _host.Clock.AfterStep += OnAfterStep;
            _registered = true;
        }

        void Start()
        {
            if (ball == null) ball = FindFirstObjectByType<BallComponent>();
            ResolveActors(true);
            ReadyActors();
        }

        /// <summary>Listens to replay start/end (retried from Update until the replay controller exists).</summary>
        void HookReplay()
        {
            if (_replay != null || Time.unscaledTime < _nextReplayScan) return;
            _nextReplayScan = Time.unscaledTime + 1f;
            _replay = ReplayController.Instance != null ? ReplayController.Instance : FindFirstObjectByType<ReplayController>();
            if (_replay != null) _replay.ReplayStateChanged += OnReplayStateChanged;
        }

        void HookBall()
        {
            if (ball == null || ball.Simulator == _hookedBall) return;
            UnhookBall();
            _hookedBall = ball.Simulator;
            if (_hookedBall == null) return;
            _hookedBall.Bounced += OnBallBounced;
            _wall.Attach(_hookedBall);
        }

        void UnhookBall()
        {
            if (_hookedBall != null) _hookedBall.Bounced -= OnBallBounced;
            _hookedBall = null;
        }

        /// <summary>Finds the actors (highest priority wins; C2's placeholders step aside for real ones).</summary>
        public void ResolveActors(bool force = false)
        {
            if (!force && Time.unscaledTime < _nextActorScan && _kicker != null && _keeper != null) return;
            _nextActorScan = Time.unscaledTime + 2f;
            _kicker = SetPieceActorFinder.FindBest<ISetPieceKicker>(k => k.Priority);
            _keeper = SetPieceActorFinder.FindBest<ISetPieceKeeper>(k => k.Priority);
            _wallVisual = SetPieceActorFinder.FindBest<ISetPieceWallVisual>(w => w.Priority);
            SetPieceActorFinder.HidePlaceholders(_kicker);
            SetPieceActorFinder.HidePlaceholders(_keeper);
            SetPieceActorFinder.HidePlaceholders(_wallVisual);
        }

        bool Alive(object actor) => actor != null && !(actor is Object o && o == null);

        // ======================================================================================================
        // Frame update: input, config changes, overlays

        void Update()
        {
            using (FifiniProfiling.Measure(SimSystem.SetPieces)) UpdateDirector();   // Stage D: profiler marker
        }

        void UpdateDirector()
        {
            if (!_registered) TryRegister();
            if (_replay == null) HookReplay();
            if (Config == null || ball == null) return;
            HookBall();
            if (!Alive(_kicker) || !Alive(_keeper)) ResolveActors();

            bool replaying = ReplayController.Instance != null && ReplayController.Instance.InReplay;
            if (!replaying && !_sequence.Busy) SyncWithConfig();

            if (keyboardShortcuts && !replaying) HandleKeys();
            if (!replaying)
            {
                if (Mode == InputMode.Placing) UpdatePlacement();
                else if (Mode == InputMode.Targeting) UpdateTargeting();
            }
            DrawOverlays();
        }

        /// <summary>Reacts to the UI changing the type/corner: moves the ball to a legal position and re-poses the actors.</summary>
        void SyncWithConfig()
        {
            var cfg = Config;
            if (_sequence.Phase != SequencePhase.Setup && _sequence.Phase != SequencePhase.Aim) return;
            bool changed = !_haveLast || cfg.Type != _lastType || cfg.Corner != _lastCorner;
            if (changed)
            {
                if (_haveLast && cfg.Type != _lastType) cfg.KickPosition = SetPieceRules.DefaultKickPosition(cfg.Type, cfg.Corner);
                _lastType = cfg.Type;
                _lastCorner = cfg.Corner;
                _haveLast = true;
            }
            if (!SetPieceRules.IsLegal(cfg.Type, cfg.Corner, cfg.KickPosition))
            {
                cfg.KickPosition = SetPieceRules.Clamp(cfg.Type, cfg.Corner, cfg.KickPosition);
                changed = true;
            }
            if (changed) PlaceBallAtKick();
            // Keep the wall in step with the UI (players, enabled) while setting up.
            int players = WallPlayers(cfg);
            if (players != _wall.Count || changed) ReadyActors();
        }

        void HandleKeys()
        {
            var cfg = Config;
            if (SetPieceInput.Pressed(SetPieceKey.Place)) OnPlacementRequested();
            if (SetPieceInput.Pressed(SetPieceKey.Target)) OnTargetRequested();
            if (SetPieceInput.Pressed(SetPieceKey.Kick)) Kick();
            if (SetPieceInput.Pressed(SetPieceKey.Cancel)) Mode = InputMode.None;

            float power = ShotPlanner.PowerOf(cfg);
            float curve = Mathf.Clamp(cfg.SideSpin / ShotPlanner.MaxSideSpin, -1f, 1f);
            ShotStyle style = cfg.Style;
            bool changed = false;
            if (SetPieceInput.Pressed(SetPieceKey.ToggleHeight))
            {
                style = style == ShotStyle.Driven ? ShotStyle.Chipped : ShotStyle.Driven;
                changed = true;
            }
            if (SetPieceInput.Pressed(SetPieceKey.PowerUp)) { power += 0.1f; changed = true; }
            if (SetPieceInput.Pressed(SetPieceKey.PowerDown)) { power -= 0.1f; changed = true; }
            if (SetPieceInput.Pressed(SetPieceKey.CurveLeft)) { curve -= 0.1f; changed = true; }
            if (SetPieceInput.Pressed(SetPieceKey.CurveRight)) { curve += 0.1f; changed = true; }
            if (changed) ShotPlanner.ApplyControls(cfg, power, curve, style);
        }

        // ---------- placement ----------

        void OnPlacementRequested()
        {
            if (!PrepareForSetup()) return;
            Mode = Mode == InputMode.Placing ? InputMode.None : InputMode.Placing;
        }

        void UpdatePlacement()
        {
            _hover = null;
            Vector2 mouse = SetPieceInput.MousePosition;
            if (SetPieceInput.PointerOverUI(mouse)) return;
            if (!RayToPlane(mouse, new Plane(Vector3.up, Vector3.zero), out Vector3 hit)) return;
            var cfg = Config;
            CornerSide side = cfg.Type == SetPieceType.Corner ? SetPieceRules.NearestCorner(hit.ToNumerics()) : cfg.Corner;
            Vector3 legal = SetPieceRules.Clamp(cfg.Type, side, hit.ToNumerics()).ToUnity();
            _hover = legal;
            if (!SetPieceInput.LeftClicked) return;
            cfg.Corner = side;
            cfg.KickPosition = legal.ToNumerics();
            _lastCorner = side;
            PlaceBallAtKick();
            ReadyActors();
            Mode = InputMode.None;
            _hover = null;
        }

        // ---------- target ----------

        void OnTargetRequested()
        {
            if (!PrepareForSetup()) return;
            Mode = Mode == InputMode.Targeting ? InputMode.None : InputMode.Targeting;
        }

        void UpdateTargeting()
        {
            _hover = null;
            Vector2 mouse = SetPieceInput.MousePosition;
            if (SetPieceInput.PointerOverUI(mouse)) return;
            var cfg = Config;
            bool exact = SetPieceInput.ShiftHeld;
            float r = BallRadius;

            if (RayToPlane(mouse, new Plane(Vector3.forward, Vector3.zero), out Vector3 goalHit)
                && ShotPlanner.GoalTargetFromPoint(goalHit.ToNumerics(), out var uv, r))
            {
                if (!exact) uv = ShotPlanner.SnapToGrid(uv);
                _hover = PitchGeometry.GoalMouthPoint(uv.X, uv.Y, r).ToUnity();
                if (SetPieceInput.LeftClicked)
                {
                    cfg.GoalTarget = uv;
                    cfg.UseCrossTarget = false;
                    FinishTargeting();
                }
                return;
            }

            if (cfg.Type == SetPieceType.Corner
                && RayToPlane(mouse, new Plane(Vector3.up, Vector3.zero), out Vector3 groundHit)
                && PitchGeometry.InsidePenaltyArea(groundHit.ToNumerics()))
            {
                var cross = new NVector3(groundHit.x, 1.8f, groundHit.z);
                _hover = cross.ToUnity();
                if (SetPieceInput.LeftClicked)
                {
                    cfg.CrossTarget = cross;
                    cfg.UseCrossTarget = true;
                    FinishTargeting();
                }
            }
        }

        void FinishTargeting()
        {
            Mode = InputMode.None;
            _hover = null;
            _sequence.BeginAim(Now);
            ReadyActors();
        }

        static bool RayToPlane(Vector2 screen, Plane plane, out Vector3 hit)
        {
            hit = default;
            var cam = Camera.main;
            if (cam == null) return false;
            Ray ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            if (!plane.Raycast(ray, out float d) || d <= 0f) return false;
            hit = ray.GetPoint(d);
            return true;
        }

        /// <summary>Leaves the replay / a finished kick so the user can set up again. False while a kick is in flight.</summary>
        bool PrepareForSetup()
        {
            if (Config == null || ball == null) return false;
            var replay = ReplayController.Instance;
            if (replay != null && replay.InReplay) replay.ExitReplay();
            if (_sequence.Phase == SequencePhase.Result || _sequence.Phase == SequencePhase.Replay) ResetToSetup();
            return !_sequence.Busy;
        }

        // ======================================================================================================
        // Kick sequence

        /// <summary>Plays the configured set piece (UI "Kick", key X). After a finished kick it resets first.</summary>
        public void Kick()
        {
            if (!PrepareForSetup()) return;
            var cfg = Config;
            Mode = InputMode.None;
            ResolveActors();
            if (!SetPieceRules.IsLegal(cfg.Type, cfg.Corner, cfg.KickPosition))
                cfg.KickPosition = SetPieceRules.Clamp(cfg.Type, cfg.Corner, cfg.KickPosition);
            PlaceBallAtKick();
            ReadyActors();
            _request = ShotPlanner.BuildRequest(cfg, BallRadius, Now);
            _sequence.RequestKick(Now);
        }

        void OnRunUp(float time)
        {
            // A focus mode (C3) owns the camera while active: only switch in Full view.
            if (Settings.Focus == FocusTarget.Full)
                ActivateCamera(Config.Type == SetPieceType.Penalty ? penaltyCamera : defaultCamera);
            _status = "Run-up";
            Vector3 ballPos = ball.Simulator.State.Position.ToUnity();
            Vector3 target = _request.Target.ToUnity();
            var cfg = Config;
            var kick = new SetPieceKick
            {
                Type = cfg.Type,
                Style = cfg.Style,
                BallPosition = ballPos,
                Target = target,
                Speed = cfg.Speed,
                SideSpin = cfg.SideSpin,
                Curve = Mathf.Clamp(cfg.SideSpin / ShotPlanner.MaxSideSpin, -1f, 1f),
                TopSpin = cfg.TopSpin,
                RunUpDistance = runUpDistance,
            };
            if (Alive(_kicker)) _kicker.BeginRunUp(kick, () => _sequence.NotifyContact(Now));
            else _sequence.NotifyContact(time);   // no kicker at all: instant kick
        }

        void OnContact(float time, bool forced)
        {
            var cfg = Config;
            if (forced && Alive(_kicker)) _kicker.Cancel();
            _kickCount++;

            string label = cfg.Type == SetPieceType.FreeKick && SetPieceRules.IsIndirect(cfg.Type, cfg.KickPosition)
                ? "Indirect free kick" : cfg.Type.ToString();
            ReplayController.Instance?.AddMarker(ReplayMarkerKind.Kick, label, time);

            // Launch: solver limited to a driven or chipped elevation range.
            var solver = ball.Solver;
            float oldMin = solver.MinElevation, oldMax = solver.MaxElevation;
            var (min, max) = ShotPlanner.ElevationRange(cfg.Style);
            solver.MinElevation = min;
            solver.MaxElevation = max;
            _request.StartTime = time;
            ball.SolveAndKick(_request);
            solver.MinElevation = oldMin;
            solver.MaxElevation = oldMax;

            var sim = ball.Simulator;
            _prevBall = sim.State.Position;
            _tracker.Begin(ball.GoalFrame != null && ball.AddGoalFrame ? ball.GoalFrame.Shapes : null, _wall.Shapes,
                           sim.Params.Radius);

            // Goalkeeper.
            _keeperActive = cfg.GoalkeeperEnabled && Alive(_keeper);
            _parryPending = false;
            _decision = default;
            if (_keeperActive)
            {
                _decision = _brain.Decide(sim.State, sim.Params, sim.Environment, time, cfg.GoalkeeperSkill,
                                          cfg.GoalkeeperReaction, seed * 7919 + _kickCount, _host.Clock.FixedDt);
                _parryPending = _decision.WillSave;
                _keeper.Dive(new KeeperDiveCommand
                {
                    Action = _decision.Action,
                    Intercept = _decision.Intercept.ToUnity(),
                    StartTime = time + _decision.StartDelay,
                    ArriveTime = time + _decision.StartDelay + _decision.MoveDuration,
                    WillSave = _decision.WillSave,
                });
            }

            // The wall jumps as the ball is struck.
            _jumpStart = _wall.Count > 0 ? time + 0.05f : float.NaN;
            _status = "Flight";
        }

        void OnAfterStep(float dt, float time)
        {
            using (FifiniProfiling.Measure(SimSystem.SetPieces)) AfterStepDirector(dt, time);
        }

        void AfterStepDirector(float dt, float time)
        {
            if (ball == null || ball.Simulator == null) return;
            var sim = ball.Simulator;

            if (!float.IsNaN(_jumpStart))
            {
                var (h, v) = FreeKickWall.JumpProfile(time - _jumpStart);
                _wall.SetJumpHeight(h, v);
                if (Alive(_wallVisual)) _wallVisual.SetJumpHeight(h);
                if (time - _jumpStart > 1f) _jumpStart = float.NaN;
            }

            if (_sequence.Phase != SequencePhase.Flight && _sequence.Phase != SequencePhase.Contact) return;

            // Keeper save: the ball reaches the keeper's plane at the planned crossing.
            if (_keeperActive && _parryPending && sim.State.Velocity.Z < 0f && sim.State.Position.Z <= _brain.LineZ + 0.15f)
            {
                _parryPending = false;
                // Only if the ball comes where the keeper went (not after a deflection off the wall or a post).
                if (_brain.CanParry(_decision, sim.State.Position))
                {
                    sim.State.Velocity = GoalkeeperBrain.ParryVelocity(sim.State.Velocity, sim.State.Position);
                    sim.State.AngularVelocity *= 0.2f;
                    _tracker.NotifySave();
                    ReplayController.Instance?.AddMarker(ReplayMarkerKind.Custom, "Save", time);
                }
            }
            // Ball went past (e.g. deflected by the wall onto another path): no save after all.
            if (_parryPending && sim.State.Position.Z < -0.5f) _parryPending = false;

            var outcome = _tracker.Update(_prevBall, sim.State.Position, sim.State.Velocity, sim.OnGround);
            _prevBall = sim.State.Position;
            if (outcome != ShotOutcome.None) _sequence.ReportOutcome(outcome, time);
        }

        void OnBallBounced(NVector3 point, NVector3 normal, float speed)
        {
            if (_sequence.Phase == SequencePhase.Flight || _sequence.Phase == SequencePhase.Contact)
                _tracker.OnBounce(point, normal);
        }

        void OnResult(ShotOutcome outcome, float time)
        {
            _parryPending = false;
            _status = outcome.ToString().ToUpperInvariant();
            Debug.Log($"[FiFini] Set piece {Config.Type}: {outcome} (keeper {_decision.Action}, save chance " +
                      $"{_decision.SaveProbability:P0}{(_decision.Reachable ? "" : ", out of reach")})");
        }

        void OnReplay(float time)
        {
            var replay = ReplayController.Instance;
            if (!autoReplay || replay == null || !replay.EnterReplay()) ResetToSetup();
        }

        void OnReplayStateChanged(bool inReplay)
        {
            if (!inReplay && _sequence.Phase == SequencePhase.Replay) ResetToSetup();
        }

        /// <summary>Back to Setup: ball on its kick position, actors ready.</summary>
        public void ResetToSetup()
        {
            if (Alive(_kicker)) _kicker.Cancel();
            _parryPending = false;
            _jumpStart = float.NaN;
            _sequence.Reset(Now);   // raises SetupStarted → ReadyActors
            PlaceBallAtKick();
            _status = "";
        }

        // ======================================================================================================
        // Actors

        void PlaceBallAtKick()
        {
            if (ball == null || Config == null) return;
            var k = Config.KickPosition;
            ball.Place(new Vector3(k.X, BallRadius, k.Z));
        }

        static int WallPlayers(SetPieceConfig cfg) =>
            cfg.Type == SetPieceType.FreeKick && cfg.WallEnabled ? Mathf.Clamp(cfg.WallPlayers, 0, FreeKickWall.MaxPlayers) : 0;

        /// <summary>Poses kicker, keeper and wall for the current config (no motion).</summary>
        void ReadyActors()
        {
            var cfg = Config;
            if (cfg == null) return;
            Vector3 ballPos = new Vector3(cfg.KickPosition.X, 0f, cfg.KickPosition.Z);
            Vector3 target = ShotPlanner.TargetPoint(cfg, BallRadius).ToUnity();

            if (Alive(_kicker))
            {
                Vector3 dir = target - ballPos;
                dir.y = 0f;
                dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.back;
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                Vector3 stand = ballPos - dir * runUpDistance - side * runUpSideOffset;
                _kicker.ResetTo(SetPiecePose.Facing(stand, ballPos));
            }

            if (Alive(_keeper))
            {
                // Without a goalkeeper the keeper waits beside the goal (keeps the actor active and findable).
                var home = cfg.GoalkeeperEnabled
                    ? new Vector3(_brain.HomeX, 0f, _brain.LineZ)
                    : new Vector3(PitchGeometry.GoalWidth / 2f + 2.5f, 0f, -1.5f);
                _keeper.Idle(SetPiecePose.Facing(home, home + Vector3.forward));
            }

            _wall.Layout(cfg.KickPosition, WallPlayers(cfg));
            if (ball != null && ball.Simulator != null) _wall.Attach(ball.Simulator);
            _feet.Clear();
            foreach (var f in _wall.Feet) _feet.Add(f.ToUnity());
            if (Alive(_wallVisual))
            {
                _wallVisual.Show(_feet, ballPos);
                _wallVisual.SetJumpHeight(0f);
            }
        }

        static void ActivateCamera(string cameraName)
        {
            var rig = CameraRig.Instance;
            // The user is flying or orbiting the camera by hand: don't take it away from them.
            if (rig != null && rig.ActiveIsUserControlled) return;
            if (rig != null && !string.IsNullOrEmpty(cameraName)) rig.Activate(cameraName);
        }

        // ======================================================================================================
        // Overlays

        void DrawOverlays()
        {
            var cfg = Config;
            bool setup = _sequence.Phase == SequencePhase.Setup || _sequence.Phase == SequencePhase.Aim;
            if (Mode == InputMode.Placing || (setup && Mode == InputMode.None && cfg.Type != SetPieceType.Penalty))
            {
                CornerSide side = cfg.Corner;
                if (Mode == InputMode.Placing && _hover.HasValue && cfg.Type == SetPieceType.Corner)
                    side = SetPieceRules.NearestCorner(_hover.Value.ToNumerics());
                DrawPolyline(ZoneOutline(cfg.Type, side), LegalColor, 0.02f);
                if (cfg.Type == SetPieceType.FreeKick) DrawPolyline(PenaltyArea, IndirectColor, 0.03f);
            }
            if (Mode == InputMode.Placing && _hover.HasValue)
            {
                bool indirect = SetPieceRules.IsIndirect(cfg.Type, _hover.Value.ToNumerics());
                DebugLines.Circle(_hover.Value + Vector3.up * 0.02f, Vector3.up, BallRadius * 2f, indirect ? IndirectColor : HoverColor);
            }

            if (Mode == InputMode.Targeting || setup)
            {
                if (Mode == InputMode.Targeting) DrawGoalGrid();
                Vector3 t = ShotPlanner.TargetPoint(cfg, BallRadius).ToUnity();
                Vector3 normal = cfg.Type == SetPieceType.Corner && cfg.UseCrossTarget ? Vector3.up : Vector3.forward;
                DebugLines.Circle(t, normal, BallRadius * 1.5f, TargetColor);
                if (_hover.HasValue && Mode == InputMode.Targeting)
                    DebugLines.Circle(_hover.Value, normal, BallRadius * 2f, HoverColor);
            }
        }

        // Stage D: the outlines were rebuilt (new List) every frame during setup; they only change with type/corner.
        static readonly List<NVector3> PenaltyArea = SetPieceRules.PenaltyAreaOutline();
        List<NVector3> _zoneOutline;
        SetPieceType _zoneType;
        CornerSide _zoneSide;

        List<NVector3> ZoneOutline(SetPieceType type, CornerSide side)
        {
            if (_zoneOutline == null || _zoneType != type || _zoneSide != side)
            {
                _zoneOutline = SetPieceRules.LegalZoneOutline(type, side);
                _zoneType = type;
                _zoneSide = side;
            }
            return _zoneOutline;
        }

        void DrawGoalGrid()
        {
            float r = BallRadius;
            for (int i = 0; i <= ShotPlanner.GridCells; i++)
            {
                float f = i / (float)ShotPlanner.GridCells;
                DebugLines.Line(PitchGeometry.GoalMouthPoint(f, 0f, r).ToUnity(), PitchGeometry.GoalMouthPoint(f, 1f, r).ToUnity(), GridColor);
                DebugLines.Line(PitchGeometry.GoalMouthPoint(0f, f, r).ToUnity(), PitchGeometry.GoalMouthPoint(1f, f, r).ToUnity(), GridColor);
            }
        }

        void DrawPolyline(List<NVector3> points, Color color, float lift)
        {
            _scratch.Clear();
            foreach (var p in points) _scratch.Add(p.ToUnity() + Vector3.up * lift);
            DebugLines.Polyline(_scratch, color);
        }

        // Stage D: OnGUI runs at least twice per frame; the status string is rebuilt only when something shown changes.
        string _statusText;
        int _statusKey;

        string StatusText(SetPieceConfig cfg)
        {
            bool indirectNow = SetPieceRules.IsIndirect(cfg.Type, cfg.KickPosition);
            int key = (int)cfg.Type;
            key = key * 31 + (indirectNow ? 1 : 0);
            key = key * 31 + (int)_sequence.Phase;
            key = key * 31 + (int)cfg.Style;
            key = key * 31 + Mathf.RoundToInt(cfg.Speed);
            key = key * 31 + Mathf.RoundToInt(cfg.SideSpin);
            key = key * 31 + (int)Mode;
            key = key * 31 + (_status != null ? _status.GetHashCode() : 0);
            if (_statusText != null && key == _statusKey) return _statusText;
            _statusKey = key;
            string mode = Mode == InputMode.Placing ? "click the pitch to place the ball"
                        : Mode == InputMode.Targeting ? "click the goal mouth (Shift = exact)" + (cfg.Type == SetPieceType.Corner ? " or the box (cross)" : "")
                        : "P place · G target · X kick · V height · arrows power/curve";
            string indirect = indirectNow ? " (indirect)" : "";
            _statusText = $"{cfg.Type}{indirect} · {_sequence.Phase} · {cfg.Style} {cfg.Speed:F0} m/s, curve {cfg.SideSpin:F0}" +
                          (string.IsNullOrEmpty(_status) ? "" : $" · {_status}") + $"\n{mode}";
            return _statusText;
        }

        void OnGUI()
        {
            if (!showStatus || Config == null) return;
            var cfg = Config;
            string text = StatusText(cfg);
            var rect = new Rect(Screen.width * 0.5f - 260f, Screen.height - 64f, 520f, 48f);
            GUI.Box(rect, GUIContent.none);
            GUI.Label(new Rect(rect.x + 8f, rect.y + 4f, rect.width - 16f, rect.height - 8f), text);
        }
    }
}
