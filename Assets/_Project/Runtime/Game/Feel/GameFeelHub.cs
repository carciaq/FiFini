using System;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Fifini.Runtime.Cloth;
using Fifini.Runtime.Diagnostics;
using Fifini.Runtime.SetPieces;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.Game.Feel
{
    /// <summary>
    /// G3b: one place where the game-feel effects (<see cref="BallTrail"/>, <see cref="GoalMoment"/>,
    /// <see cref="GameCameraShake"/>, <see cref="GameAudio"/>) get their events from. It listens to existing public events
    /// only — the game director's <see cref="IGameSession"/> (through <see cref="GameDirectorLocator"/>), the
    /// <see cref="SetPieceDirector"/> (<c>BallLaunched</c>, <c>ShotDecided</c>), the ball's <see cref="BallSimulator"/>
    /// (<c>Kicked</c>, <c>Bounced</c>) and the goal net's <see cref="ClothBallCoupling"/> (<c>ImpulseApplied</c>) — and
    /// re-raises them as game-feel events. Every source may appear late, be replaced or be destroyed: missing ones are
    /// looked for about once a second, replaced ones are re-bound. No allocations in steady state.
    /// <para>Events coming from the simulation (<see cref="Kicked"/>, <see cref="FrameHit"/>, <see cref="Bounced"/>,
    /// <see cref="NetHit"/>, <see cref="Launched"/>, <see cref="ShotDecided"/>, <see cref="GoalScored"/>) are raised from
    /// inside the clock's step, i.e. during <c>SimulationHost.Update</c>, on the main thread.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameFeelHub : MonoBehaviour
    {
        [SerializeField] BallComponent ball;
        [SerializeField] SetPieceDirector setPieces;
        [SerializeField] GoalNetCloth net;

        [Tooltip("Simulated seconds between two goal-frame hits / two net hits that are reported separately.")]
        [SerializeField] float hitCooldown = 0.12f;
        [Tooltip("A ball that jumps farther than this (m) between frames while at rest was placed back: BallReset.")]
        [SerializeField] float teleportDistance = 0.5f;

        public static GameFeelHub Instance { get; private set; }

        // ------------------------------------------------------------------------------------------------------
        // Events

        /// <summary>The ball was kicked (any kick, also the benchmark's): (position, speed m/s).</summary>
        public event Action<Vector3, float> Kicked;
        /// <summary>The ball hit a post or the crossbar: (contact point, normal speed m/s).</summary>
        public event Action<Vector3, float> FrameHit;
        /// <summary>Any other ball contact (ground, wall): (contact point, normal speed m/s).</summary>
        public event Action<Vector3, float> Bounced;
        /// <summary>The ball started touching the goal net: (ball position, ball speed m/s before the net's impulse).</summary>
        public event Action<Vector3, float> NetHit;
        /// <summary>The set-piece ball was launched at foot contact.</summary>
        public event Action Launched;
        /// <summary>The set-piece shot was decided.</summary>
        public event Action<ShotOutcome> ShotDecided;
        /// <summary>The whole ball crossed the goal line inside the goal (raised with <see cref="ShotDecided"/>(Goal)).</summary>
        public event Action GoalScored;
        /// <summary>The ball was put back for the next shot (the game entered Aim / LevelIntro / Menu, or the ball was
        /// teleported while at rest).</summary>
        public event Action BallReset;
        /// <summary>Session phase change (from the current game director's session).</summary>
        public event Action<GamePhase, GamePhase> PhaseChanged;
        /// <summary>Session shot result.</summary>
        public event Action<ShotResult> ShotResolved;

        // ------------------------------------------------------------------------------------------------------
        // State

        public BallComponent Ball { get => ball; set => ball = value; }
        public SetPieceDirector SetPieces { get => setPieces; set => setPieces = value; }
        public GoalNetCloth Net { get => net; set => net = value; }

        public IGameDirector Director => GameDirectorLocator.Current;
        public IGameSession Session => _session;
        public GamePhase Phase => _session != null ? _session.Phase : GamePhase.Menu;
        public bool Paused => GameDirectorLocator.Current != null && GameDirectorLocator.Current.Paused;

        public bool BenchmarkRunning
        {
            get
            {
                var bench = BenchmarkRunner.Instance;
                return bench != null && bench.Running;
            }
        }

        public SimSettings Settings
        {
            get
            {
                var host = SimulationHost.Instance;
                return host != null ? host.Settings : null;
            }
        }

        /// <summary>Simulated time of the clock (0 without a host).</summary>
        public float SimTime
        {
            get
            {
                var host = SimulationHost.Instance;
                return host != null && host.Clock != null ? host.Clock.Time : 0f;
            }
        }

        /// <summary>True from <see cref="Launched"/> until the shot is decided or the ball is reset.</summary>
        public bool ShotInFlight { get; private set; }

        /// <summary>Rendered ball position (the ball's transform), or zero without a ball.</summary>
        public Vector3 BallPosition => ball != null ? ball.transform.position : Vector3.zero;

        IGameSession _session;
        SetPieceDirector _boundSetPieces;
        BallSimulator _sim;
        ClothBallCoupling _coupling;
        float _nextSearch;
        float _lastFrameHit = float.NegativeInfinity, _lastNetHit = float.NegativeInfinity;
        NVector3 _lastBallPos;
        bool _haveLastBallPos;

        // ======================================================================================================
        // Lifecycle

        void OnEnable()
        {
            if (Instance == null) Instance = this;
            GameDirectorLocator.Changed += OnDirectorChanged;
            BindSession(GameDirectorLocator.Current);
            ResolveSources(force: true);
        }

        void OnDisable()
        {
            GameDirectorLocator.Changed -= OnDirectorChanged;
            BindSession(null);
            BindSetPieces(null);
            BindBall(null);
            BindCoupling(null);
            ShotInFlight = false;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            ResolveSources(force: false);

            // Teleport detection: the ball was placed back (at rest, far from where it was).
            if (_sim != null)
            {
                NVector3 p = _sim.State.Position;
                if (_haveLastBallPos && _sim.State.Velocity.LengthSquared() < 1e-6f &&
                    NVector3.DistanceSquared(p, _lastBallPos) > teleportDistance * teleportDistance)
                    RaiseReset();
                _lastBallPos = p;
                _haveLastBallPos = true;
            }
        }

        void ResolveSources(bool force)
        {
            // Re-bind what changed (cheap reference checks every frame).
            if (_boundSetPieces != null && setPieces != _boundSetPieces) BindSetPieces(null);
            if (setPieces != null && _boundSetPieces == null) BindSetPieces(setPieces);
            var sim = ball != null ? ball.Simulator : null;
            if (sim != _sim) BindBall(sim);
            var coupling = net != null ? net.Coupling : null;
            if (coupling != _coupling) BindCoupling(coupling);

            bool missing = ball == null || setPieces == null || net == null;
            if (!missing || (!force && Time.unscaledTime < _nextSearch)) return;
            _nextSearch = Time.unscaledTime + 1f;
            if (ball == null) ball = FindFirstObjectByType<BallComponent>();
            if (setPieces == null)
                setPieces = SetPieceDirector.Instance != null ? SetPieceDirector.Instance : FindFirstObjectByType<SetPieceDirector>();
            if (net == null) net = FindFirstObjectByType<GoalNetCloth>();
            if (setPieces != null && _boundSetPieces == null) BindSetPieces(setPieces);
            sim = ball != null ? ball.Simulator : null;
            if (sim != _sim) BindBall(sim);
            coupling = net != null ? net.Coupling : null;
            if (coupling != _coupling) BindCoupling(coupling);
        }

        // ======================================================================================================
        // Binding

        void OnDirectorChanged(IGameDirector director) => BindSession(director);

        void BindSession(IGameDirector director)
        {
            if (_session != null)
            {
                _session.PhaseChanged -= OnPhaseChanged;
                _session.ShotResolved -= OnShotResolved;
            }
            _session = director != null ? director.Session : null;
            if (_session != null)
            {
                _session.PhaseChanged += OnPhaseChanged;
                _session.ShotResolved += OnShotResolved;
            }
        }

        void BindSetPieces(SetPieceDirector director)
        {
            // A destroyed director's C# events can still be unsubscribed (the managed object is alive).
            if (!ReferenceEquals(_boundSetPieces, null))
            {
                _boundSetPieces.BallLaunched -= OnBallLaunched;
                _boundSetPieces.ShotDecided -= OnShotDecided;
            }
            _boundSetPieces = director;
            if (director != null)
            {
                director.BallLaunched += OnBallLaunched;
                director.ShotDecided += OnShotDecided;
            }
        }

        void BindBall(BallSimulator sim)
        {
            if (_sim != null)
            {
                _sim.Kicked -= OnBallKicked;
                _sim.Bounced -= OnBallBounced;
            }
            _sim = sim;
            _haveLastBallPos = false;
            if (_sim != null)
            {
                _sim.Kicked += OnBallKicked;
                _sim.Bounced += OnBallBounced;
            }
        }

        void BindCoupling(ClothBallCoupling coupling)
        {
            if (_coupling != null) _coupling.ImpulseApplied -= OnNetImpulse;
            _coupling = coupling;
            if (_coupling != null) _coupling.ImpulseApplied += OnNetImpulse;
        }

        // ======================================================================================================
        // Handlers

        void OnPhaseChanged(GamePhase from, GamePhase to)
        {
            PhaseChanged?.Invoke(from, to);
            if (to == GamePhase.Aim || to == GamePhase.LevelIntro || to == GamePhase.Menu) RaiseReset();
        }

        void OnShotResolved(ShotResult result) => ShotResolved?.Invoke(result);

        void OnBallLaunched(float time)
        {
            ShotInFlight = true;
            Launched?.Invoke();
        }

        void OnShotDecided(ShotOutcome outcome)
        {
            ShotInFlight = false;
            ShotDecided?.Invoke(outcome);
            if (outcome == ShotOutcome.Goal) GoalScored?.Invoke();
        }

        void OnBallKicked(BallState state)
        {
            Kicked?.Invoke(new Vector3(state.Position.X, state.Position.Y, state.Position.Z), state.Velocity.Length());
        }

        void OnBallBounced(NVector3 point, NVector3 normal, float speed)
        {
            var p = new Vector3(point.X, point.Y, point.Z);
            if (GameFeelMath.IsGoalFrameContact(point))
            {
                float now = SimTime;
                if (now - _lastFrameHit < hitCooldown && now >= _lastFrameHit) return;
                _lastFrameHit = now;
                FrameHit?.Invoke(p, speed);
            }
            else Bounced?.Invoke(p, speed);
        }

        void OnNetImpulse(NVector3 impulse)
        {
            if (_sim == null) return;
            float now = SimTime;
            bool fresh = !(now - _lastNetHit < hitCooldown && now >= _lastNetHit);
            _lastNetHit = now;   // continuous contact keeps extending the quiet period
            if (!fresh) return;
            float mass = _sim.Params != null ? Mathf.Max(1e-3f, _sim.Params.Mass) : 0.43f;
            float speed = _sim.State.Velocity.Length() + impulse.Length() / mass;
            var p = _sim.State.Position;
            NetHit?.Invoke(new Vector3(p.X, p.Y, p.Z), speed);
        }

        void RaiseReset()
        {
            ShotInFlight = false;
            if (_sim != null)
            {
                _lastBallPos = _sim.State.Position;
                _haveLastBallPos = true;
            }
            BallReset?.Invoke();
        }
    }
}
