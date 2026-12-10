using System;
using Fifini.Core.Ball;
using Fifini.Core.Diagnostics;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Fifini.Runtime.Diagnostics;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>
    /// Plays one set-piece shot at a time for the game (G2c): the "engine" behind <c>GameDirector</c>.
    /// Owns the <see cref="SetPieceSequence"/> (registered with the simulation clock), the free-kick wall capsules
    /// (<see cref="FreeKickWall"/>, added to the ball's obstacles), the <see cref="GoalkeeperBrain"/> and the
    /// <see cref="ShotOutcomeTracker"/>; drives whatever <see cref="ISetPieceKicker"/>, <see cref="ISetPieceKeeper"/> and
    /// <see cref="ISetPieceWallVisual"/> are in the scene (highest priority wins, C2's mannequins are the fallback).
    /// <para>The set piece (type, kick position, wall, keeper) is read from <c>SimSettings.SetPiece</c>, which the game
    /// fills from the level (<see cref="LevelShotTuning.ApplySetPiece"/>). Flow: <see cref="PrepareShot"/> (ball and
    /// actors placed, instant) → <see cref="PlayShot"/> (run-up; the ball is launched with the given velocity/spin at
    /// foot contact, <see cref="BallLaunched"/>) → <see cref="ShotDecided"/>.</para>
    /// <para>No input, no cameras, no UI: the game director and the camera director (G2d) react to the game phases.
    /// <see cref="Kick"/> / <see cref="ResetToSetup"/> remain for the benchmark (solver shot at
    /// <see cref="SetPieceConfig.GoalTarget"/>).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SetPieceDirector : MonoBehaviour
    {
        [SerializeField] BallComponent ball;
        [Tooltip("Seed of the goalkeeper's save roll (combined with the kick number).")]
        [SerializeField] int seed = 1234;
        [Tooltip("Distance behind the ball where the kicker waits, m.")]
        [SerializeField] float runUpDistance = 2.6f;
        [Tooltip("Sideways offset of the run-up (angled approach), m.")]
        [SerializeField] float runUpSideOffset = 1.0f;
        [Tooltip("After a result, go back to the setup on its own (benchmark / no game director). The game director turns this off.")]
        [SerializeField] bool autoReset = true;
        [SerializeField] bool logResults = true;

        readonly SetPieceSequence _sequence = new SetPieceSequence();
        readonly FreeKickWall _wall = new FreeKickWall();
        readonly GoalkeeperBrain _brain = new GoalkeeperBrain();
        readonly ShotOutcomeTracker _tracker = new ShotOutcomeTracker();
        readonly System.Collections.Generic.List<Vector3> _feet = new System.Collections.Generic.List<Vector3>();

        SimulationHost _host;
        bool _registered;
        BallSimulator _hookedBall;
        ISetPieceKicker _kicker;
        ISetPieceKeeper _keeper;
        ISetPieceWallVisual _wallVisual;
        float _nextActorScan;

        // The shot being played: an explicit launch (game) or a solver request (benchmark).
        bool _useLaunch;
        ShotLaunch _launch;
        ShotRequest _request;

        KeeperDecision _decision;
        float _contactTime;
        bool _wallReaction;
        bool _keeperActive, _parryPending;
        float _jumpStart = float.NaN;
        int _kickCount;
        NVector3 _prevBall;
        bool _haveLegacyType;
        SetPieceType _legacyType;

        public SetPieceSequence Sequence => _sequence;
        public FreeKickWall Wall => _wall;
        public GoalkeeperBrain Brain => _brain;
        public ShotOutcomeTracker Tracker => _tracker;
        public KeeperDecision LastKeeperDecision => _decision;
        public ShotOutcome LastOutcome => _sequence.Outcome;
        public ISetPieceKicker Kicker => _kicker;
        public ISetPieceKeeper Keeper => _keeper;

        /// <summary>True between <see cref="PlayShot"/>/<see cref="Kick"/> and the result.</summary>
        public bool ShotInProgress => _sequence.Busy;

        /// <summary>Back to setup on its own after a result (see the field tooltip).</summary>
        public bool AutoReset { get => autoReset; set => autoReset = value; }

        /// <summary>The run-up started (simulated time).</summary>
        public event Action<float> RunUpStarted;
        /// <summary>The foot met the ball and the ball was launched (simulated time).</summary>
        public event Action<float> BallLaunched;
        /// <summary>The shot is decided. For a goal, <see cref="Tracker"/>.<see cref="ShotOutcomeTracker.GoalLinePoint"/>
        /// is where the ball centre crossed the goal line.</summary>
        public event Action<ShotOutcome> ShotDecided;

        /// <summary>The director of the scene (null before its OnEnable).</summary>
        public static SetPieceDirector Instance { get; private set; }

        /// <summary>Transform of the kicker in use (C1's player if present, else the placeholder), or null.</summary>
        public Transform KickerTransform => Alive(_kicker) && _kicker is Component c ? c.transform : null;

        /// <summary>Transform of the goalkeeper in use, or null.</summary>
        public Transform KeeperTransform => Alive(_keeper) && _keeper is Component c ? c.transform : null;

        public BallComponent Ball { get => ball; set => ball = value; }

        SimSettings Settings => _host != null ? _host.Settings : null;
        SetPieceConfig Config => Settings != null ? Settings.SetPiece : null;
        float Now => _host != null && _host.Clock != null ? _host.Clock.Time : 0f;
        float BallRadius => ball != null && ball.Simulator != null ? ball.Simulator.Params.Radius : 0.11f;

        // ======================================================================================================
        // Lifecycle

        void Awake()
        {
            _sequence.TimeoutOutcome = () => _tracker.Finish();
            _sequence.RunUpStarted += OnRunUp;
            _sequence.ContactReached += OnContact;
            _sequence.ResultReached += OnResult;
            _sequence.ReplayStarted += OnReplay;
        }

        void OnEnable()
        {
            if (Instance == null) Instance = this;
            TryRegister();
        }

        void OnDisable()
        {
            if (_registered && _host != null)
            {
                _host.Unregister(_sequence);
                if (_host.Clock != null) _host.Clock.AfterStep -= OnAfterStep;
            }
            _registered = false;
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
            TryRegister();
            HookBall();
            ResolveActors(true);
            ReadyActors();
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

        static bool Alive(object actor) => actor != null && !(actor is UnityEngine.Object o && o == null);

        void Update()
        {
            using (FifiniProfiling.Measure(SimSystem.SetPieces))
            {
                if (!_registered) TryRegister();
                if (ball == null) return;
                HookBall();
                if (!Alive(_kicker) || !Alive(_keeper)) ResolveActors();
            }
        }

        // ======================================================================================================
        // Commands

        /// <summary>
        /// Instant reset for the next shot: cancels any run-up or dive, puts the ball at rest on
        /// <see cref="SetPieceConfig.KickPosition"/>, lays out the wall and poses kicker and keeper. Nothing else is woken.
        /// </summary>
        public void PrepareShot()
        {
            if (!_registered) TryRegister();
            HookBall();
            if (Alive(_kicker)) _kicker.Cancel();
            _parryPending = false;
            _keeperActive = false;
            _jumpStart = float.NaN;
            _sequence.Reset(Now);
            PlaceBallAtKick();
            ReadyActors();
        }

        /// <summary>
        /// Plays the prepared set piece with an explicit launch: the kicker runs up toward the launch direction and the
        /// ball is kicked with <paramref name="launch"/> at foot contact (immediately without a kicker). False while a
        /// shot is in progress or before the director is ready.
        /// </summary>
        public bool PlayShot(ShotLaunch launch)
        {
            if (Config == null || ball == null || _sequence.Busy) return false;
            if (_sequence.Phase == SequencePhase.Result || _sequence.Phase == SequencePhase.Replay) PrepareShot();
            ResolveActors();
            _useLaunch = true;
            _launch = launch;
            return _sequence.RequestKick(Now);
        }

        /// <summary>
        /// Benchmark / legacy shot: places the configured set piece (a type change moves the ball to that type's default
        /// spot) and plays a solver shot at <see cref="SetPieceConfig.GoalTarget"/>.
        /// </summary>
        public void Kick()
        {
            var cfg = Config;
            if (cfg == null || ball == null || _sequence.Busy) return;
            if (!_haveLegacyType || cfg.Type != _legacyType)
            {
                if (_haveLegacyType) cfg.KickPosition = SetPieceRules.DefaultKickPosition(cfg.Type, cfg.Corner);
                _legacyType = cfg.Type;
                _haveLegacyType = true;
            }
            if (!SetPieceRules.IsLegal(cfg.Type, cfg.Corner, cfg.KickPosition))
                cfg.KickPosition = SetPieceRules.Clamp(cfg.Type, cfg.Corner, cfg.KickPosition);
            PrepareShot();
            ResolveActors();
            _useLaunch = false;
            _request = ShotPlanner.BuildRequest(cfg, BallRadius, Now);
            _sequence.RequestKick(Now);
        }

        /// <summary>Back to setup (kept for the benchmark): same as <see cref="PrepareShot"/>.</summary>
        public void ResetToSetup() => PrepareShot();

        // ======================================================================================================
        // Kick sequence

        void OnRunUp(float time)
        {
            RunUpStarted?.Invoke(time);
            var cfg = Config;
            Vector3 ballPos = ball.Simulator.State.Position.ToUnity();
            SetPieceKick kick;
            if (_useLaunch) kick = KickFromLaunch(cfg, ballPos, _launch);
            else
            {
                kick = new SetPieceKick
                {
                    Type = cfg.Type,
                    Style = cfg.Style,
                    BallPosition = ballPos,
                    Target = _request.Target.ToUnity(),
                    Speed = cfg.Speed,
                    SideSpin = cfg.SideSpin,
                    Curve = Mathf.Clamp(cfg.SideSpin / ShotPlanner.MaxSideSpin, -1f, 1f),
                    TopSpin = cfg.TopSpin,
                };
            }
            kick.RunUpDistance = runUpDistance;
            if (Alive(_kicker)) _kicker.BeginRunUp(kick, () => _sequence.NotifyContact(Now));
            else _sequence.NotifyContact(time);   // no kicker at all: instant kick
        }

        /// <summary>The kicker's view of an explicit launch: aim point ahead along the launch direction, spin and style.</summary>
        static SetPieceKick KickFromLaunch(SetPieceConfig cfg, Vector3 ballPos, ShotLaunch launch)
        {
            Vector3 v = launch.Velocity.ToUnity();
            Vector3 w = launch.AngularVelocity.ToUnity();
            Vector3 flat = new Vector3(v.x, 0f, v.z);
            Vector3 dir = flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.back;
            float reach = Mathf.Max(8f, new Vector2(ballPos.x, ballPos.z).magnitude);
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            float elevation = Mathf.Atan2(v.y, flat.magnitude);
            return new SetPieceKick
            {
                Type = cfg.Type,
                Style = elevation > 0.3f ? ShotStyle.Chipped : ShotStyle.Driven,
                BallPosition = ballPos,
                Target = ballPos + dir * reach + Vector3.up * Mathf.Clamp(Mathf.Tan(elevation) * reach * 0.5f, 0f, 2.3f),
                Speed = v.magnitude,
                SideSpin = w.y,
                Curve = Mathf.Clamp(w.y / ShotPlanner.MaxSideSpin, -1f, 1f),
                TopSpin = Vector3.Dot(w, right),
            };
        }

        void OnContact(float time, bool forced)
        {
            var cfg = Config;
            if (forced && Alive(_kicker)) _kicker.Cancel();
            _kickCount++;

            var sim = ball.Simulator;
            if (_useLaunch)
            {
                ball.Kick(_launch.Velocity.ToUnity(), _launch.AngularVelocity.ToUnity());
            }
            else
            {
                // Solver limited to a driven or chipped elevation range.
                var solver = ball.Solver;
                float oldMin = solver.MinElevation, oldMax = solver.MaxElevation;
                var (min, max) = ShotPlanner.ElevationRange(cfg.Style);
                solver.MinElevation = min;
                solver.MaxElevation = max;
                _request.StartTime = time;
                ball.SolveAndKick(_request);
                solver.MinElevation = oldMin;
                solver.MaxElevation = oldMax;
            }

            _prevBall = sim.State.Position;
            _tracker.Begin(ball.GoalFrame != null && ball.AddGoalFrame ? ball.GoalFrame.Shapes : null, _wall.Shapes,
                           sim.Params.Radius);

            // Goalkeeper.
            _keeperActive = cfg.GoalkeeperEnabled && Alive(_keeper);
            _parryPending = false;
            _decision = default;
            _contactTime = time;
            _wallReaction = false;
            if (_keeperActive)
            {
                _decision = _brain.Decide(sim.State, sim.Params, sim.Environment, time, cfg.GoalkeeperSkill,
                                          cfg.GoalkeeperReaction, seed * 7919 + _kickCount, _host.Clock.FixedDt);
                CommandKeeper();
            }

            // The wall jumps as the ball is struck.
            _jumpStart = _wall.Count > 0 ? time + 0.05f : float.NaN;
            BallLaunched?.Invoke(time);
        }

        void OnAfterStep(float dt, float time)
        {
            using (FifiniProfiling.Measure(SimSystem.SetPieces)) AfterStepDirector(time);
        }

        void AfterStepDirector(float time)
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

            // Off the wall: the ball has a new path, so the keeper plans again unless he is already diving.
            if (_keeperActive && !_wallReaction && _tracker.HitWall && !_tracker.Decided)
            {
                _wallReaction = true;
                if (_brain.ReactToDeflection(ref _decision, sim.State, sim.Params, sim.Environment, time, time - _contactTime,
                                             Config.GoalkeeperSkill, seed * 7919 + _kickCount + 31, _host.Clock.FixedDt))
                    CommandKeeper();
            }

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
                }
            }
            // Ball went past (e.g. deflected by the wall onto another path): no save after all.
            if (_parryPending && sim.State.Position.Z < -0.5f) _parryPending = false;

            var outcome = _tracker.Update(_prevBall, sim.State.Position, sim.State.Velocity, sim.OnGround);
            _prevBall = sim.State.Position;
            if (outcome != ShotOutcome.None) _sequence.ReportOutcome(outcome, time);
        }

        /// <summary>Sends the current keeper decision to the keeper actor.</summary>
        void CommandKeeper()
        {
            _parryPending = _decision.WillSave;
            _keeper.Dive(new KeeperDiveCommand
            {
                Action = _decision.Action,
                Intercept = _decision.Intercept.ToUnity(),
                StartTime = _contactTime + _decision.StartDelay,
                ArriveTime = _contactTime + _decision.StartDelay + _decision.MoveDuration,
                WillSave = _decision.WillSave,
            });
        }

        void OnBallBounced(NVector3 point, NVector3 normal, float speed)
        {
            if (_sequence.Phase == SequencePhase.Flight || _sequence.Phase == SequencePhase.Contact)
                _tracker.OnBounce(point, normal);
        }

        void OnResult(ShotOutcome outcome, float time)
        {
            _parryPending = false;
            if (logResults)
                Debug.Log($"[FiFini] Set piece {Config.Type}: {outcome} (keeper {_decision.Action}, save chance " +
                          $"{_decision.SaveProbability:P0}{(_decision.Reachable ? "" : ", out of reach")})");
            ShotDecided?.Invoke(outcome);
        }

        /// <summary>After the result hold: back to setup only in auto-reset mode (the game director resets itself).</summary>
        void OnReplay(float time)
        {
            if (autoReset) PrepareShot();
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
            Vector3 aim = PitchGeometry.GoalMouthPoint(0.5f, 0.5f, BallRadius).ToUnity();

            if (Alive(_kicker))
            {
                Vector3 dir = aim - ballPos;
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
    }
}
