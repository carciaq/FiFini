using System;
using Fifini.Core.Ball;
using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using Fifini.Runtime.SetPieces;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.Game
{
    /// <summary>
    /// G2c: runs the game. Owns the <see cref="GameSession"/> (over <see cref="LevelCatalog.CreateAll"/>), applies each
    /// level to the set piece, the wind and the shot tuning, takes the swipe from <see cref="SwipeShotInput"/>, plays
    /// the shot through the <see cref="SetPieceDirector"/> (run-up, launch at foot contact, keeper, wall, outcome) and
    /// reports it to the session. Registers itself in <see cref="GameDirectorLocator"/>.
    /// <para>Flow per <see cref="GamePhase"/>: Menu (auto start or Space/Enter/click) → LevelIntro (level applied, ball
    /// placed; <see cref="introSeconds"/> or a click) → Aim (swipe accepted) → RunUp → Flight (SetShotPhase at foot
    /// contact) → Result (<see cref="resultSeconds"/>) → next shot (ball back in place instantly) / LevelComplete /
    /// LevelFailed (<see cref="levelEndSeconds"/>) → … → GameOver (Space/Enter/click) → Menu.</para>
    /// <para>Pause (<see cref="Paused"/>, Esc when not dragging a swipe): <c>SimSettings.Paused</c> and no swipe input;
    /// the director's own timers stop too. Timers use unscaled real time (slow motion does not stretch the menus).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameDirector : MonoBehaviour, IGameDirector
    {
        [SerializeField] SetPieceDirector setPieces;
        [SerializeField] SwipeShotInput swipeInput;
        [SerializeField] BallComponent ball;

        [Header("Flow")]
        [Tooltip("Start a run on its own from the menu (there is no menu UI before Phase 3).")]
        [SerializeField] bool autoStart = true;
        [SerializeField] float autoStartDelay = 1f;
        [Tooltip("Real seconds the level intro is shown before the first shot (a click or Space skips it).")]
        [SerializeField] float introSeconds = 1.5f;
        [Tooltip("Real seconds the shot result is held before the next shot.")]
        [SerializeField] float resultSeconds = 1.5f;
        [Tooltip("Real seconds 'level complete' / 'level failed' is held.")]
        [SerializeField] float levelEndSeconds = 2f;
        [Tooltip("Real seconds after which a shot that is still not decided counts as a miss (safety net; the set-piece " +
                 "sequence itself decides after 6 simulated seconds).")]
        [SerializeField] float shotSafetySeconds = 12f;
        [Tooltip("A left click anywhere also confirms (start from the menu, skip the level intro, leave game over). " +
                 "The game UI (G3a) turns this off and calls Confirm() from its own buttons / cards instead.")]
        [SerializeField] bool clickToConfirm = true;

        [Header("Debug")]
        [Tooltip("Small text readout (top right) until the Phase 3 HUD exists.")]
        [SerializeField] bool showDebugReadout = true;
        [SerializeField] bool logEvents = true;

        /// <summary>
        /// Extra condition for taking a swipe in the Aim phase (e.g. the aim camera has finished its blend). Null = always
        /// ready. Set by the camera director (G2d) at integration.
        /// </summary>
        public static Func<bool> AimReadyGate;

        GameSession _session;
        readonly SwipeShotMapper _mapper = new SwipeShotMapper();
        readonly ShotLaunchModel _launchModel = new ShotLaunchModel();
        readonly DrawnShotSolver _drawnShot = new DrawnShotSolver();
        bool _paused;
        bool _shotPending;
        float _phaseTime;
        bool _wasDragging;
        float _nextResolve;
        bool _benchmarkWasRunning;
        ShotIntent _lastIntent;
        ShotResult _lastResult;
        bool _haveResult;

        public IGameSession Session => Rules;

        /// <summary>The session with its G2b extras (attempt, goals still needed, …).</summary>
        public GameSession Rules => _session ??= new GameSession(LevelCatalog.CreateAll());

        public SetPieceDirector SetPieces { get => setPieces; set => setPieces = value; }
        public SwipeShotInput SwipeInput { get => swipeInput; set => SetSwipeInput(value); }
        public BallComponent Ball { get => ball; set => ball = value; }
        public bool AutoStart { get => autoStart; set => autoStart = value; }

        /// <summary>(G3a) Left click confirms like Space / Enter (default true). The game UI turns it off.</summary>
        public bool ClickToConfirm { get => clickToConfirm; set => clickToConfirm = value; }

        /// <summary>(G3a) The IMGUI debug text readout (top right). The game UI turns it off.</summary>
        public bool ShowDebugReadout { get => showDebugReadout; set => showDebugReadout = value; }

        /// <summary>(G3a) Real seconds spent in the current phase (stops while paused).</summary>
        public float PhaseTime => _phaseTime;

        /// <summary>(G3a) Real seconds the level intro is shown before the first shot.</summary>
        public float IntroSeconds => introSeconds;

        /// <summary>Intent of the last shot played (for HUD / debugging).</summary>
        public ShotIntent LastIntent => _lastIntent;

        public bool Paused
        {
            get => _paused;
            set
            {
                _paused = value;
                var host = SimulationHost.Find();
                if (host != null && host.Settings != null) host.Settings.Paused = value;
                if (value && swipeInput != null) swipeInput.AcceptInput = false;
                if (logEvents) Debug.Log(value ? "[FiFini] Game paused" : "[FiFini] Game resumed");
            }
        }

        // ======================================================================================================
        // Lifecycle

        void Awake()
        {
            Rules.PhaseChanged += OnPhaseChanged;
            Rules.ShotResolved += OnShotResolved;
            Rules.LevelCompleted += OnLevelCompleted;
            Rules.LevelFailed += OnLevelFailed;
            Rules.GameOver += OnGameOver;
        }

        void OnEnable()
        {
            GameDirectorLocator.Set(this);
            HookSetPieces(true);
            HookSwipe(swipeInput, true);
        }

        void OnDisable()
        {
            HookSetPieces(false);
            HookSwipe(swipeInput, false);
            if (_paused) Paused = false;
            GameDirectorLocator.Clear(this);
        }

        void OnDestroy()
        {
            if (_session == null) return;
            _session.PhaseChanged -= OnPhaseChanged;
            _session.ShotResolved -= OnShotResolved;
            _session.LevelCompleted -= OnLevelCompleted;
            _session.LevelFailed -= OnLevelFailed;
            _session.GameOver -= OnGameOver;
        }

        void Start()
        {
            ResolveReferences();
            if (swipeInput != null) swipeInput.AcceptInput = false;
        }

        void ResolveReferences()
        {
            if (ball == null) ball = FindFirstObjectByType<BallComponent>();
            if (setPieces == null)
            {
                setPieces = SetPieceDirector.Instance != null ? SetPieceDirector.Instance : FindFirstObjectByType<SetPieceDirector>();
                if (setPieces != null && Application.isPlaying && isActiveAndEnabled) HookSetPieces(true);
            }
            if (setPieces != null)
            {
                setPieces.AutoReset = false;
                if (setPieces.Ball == null) setPieces.Ball = ball;
            }
            if (swipeInput == null) SetSwipeInput(FindFirstObjectByType<SwipeShotInput>());
            if (swipeInput != null && swipeInput.Ball == null && ball != null) swipeInput.Ball = ball.transform;
        }

        void SetSwipeInput(SwipeShotInput input)
        {
            if (input == swipeInput) return;
            bool live = Application.isPlaying && isActiveAndEnabled;
            if (live) HookSwipe(swipeInput, false);
            swipeInput = input;
            if (live) HookSwipe(swipeInput, true);
        }

        bool _setPiecesHooked;
        SetPieceDirector _hookedSetPieces;

        void HookSetPieces(bool on)
        {
            if (_setPiecesHooked && _hookedSetPieces != null)
            {
                _hookedSetPieces.BallLaunched -= OnBallLaunched;
                _hookedSetPieces.ShotDecided -= OnShotDecided;
            }
            _setPiecesHooked = false;
            _hookedSetPieces = null;
            if (!on || setPieces == null) return;
            setPieces.BallLaunched += OnBallLaunched;
            setPieces.ShotDecided += OnShotDecided;
            _hookedSetPieces = setPieces;
            _setPiecesHooked = true;
        }

        void HookSwipe(SwipeShotInput input, bool on)
        {
            if (input == null) return;
            input.SwipeCompleted -= OnSwipeCompleted;
            if (on) input.SwipeCompleted += OnSwipeCompleted;
        }

        // ======================================================================================================
        // IGameDirector

        public void StartRun()
        {
            ResolveReferences();
            CancelShot();
            bool wasIntro = Rules.Phase == GamePhase.LevelIntro;
            Rules.StartRun();
            if (wasIntro) EnterPhase(GamePhase.LevelIntro);   // no PhaseChanged when the phase stays LevelIntro
        }

        public void ReturnToMenu()
        {
            CancelShot();
            Rules.ReturnToMenu();
        }

        /// <summary>(G3a) Toggles <see cref="Paused"/>.</summary>
        public void TogglePause() => Paused = !_paused;

        /// <summary>
        /// (G3a) What Space / Enter does, for UI buttons and cards: Menu → <see cref="StartRun"/>; LevelIntro → first shot;
        /// LevelComplete / LevelFailed → next level or retry without waiting for the timer; GameOver → Menu.
        /// Ignored while paused and in the first moments of a phase (so one click can't skip two screens).
        /// </summary>
        public void Confirm()
        {
            if (_paused) return;
            var session = Rules;
            switch (session.Phase)
            {
                case GamePhase.Menu:
                    StartRun();
                    break;
                case GamePhase.LevelIntro:
                    if (_phaseTime > 0.2f) session.BeginShots();
                    break;
                case GamePhase.LevelComplete:
                case GamePhase.LevelFailed:
                    if (_phaseTime > 0.4f) session.Continue();
                    break;
                case GamePhase.GameOver:
                    if (_phaseTime > 0.5f) session.Continue();
                    break;
            }
        }

        /// <summary>(G3a) Quits the application (leaves play mode in the editor).</summary>
        public void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ======================================================================================================
        // Frame update

        void Update()
        {
            if ((setPieces == null || ball == null || swipeInput == null) && Time.unscaledTime >= _nextResolve)
            {
                _nextResolve = Time.unscaledTime + 1f;
                ResolveReferences();
            }

            // The benchmark drives the set pieces itself: hold the game flow while it runs, then restore the level.
            var bench = Fifini.Runtime.Diagnostics.BenchmarkRunner.Instance;
            bool benchmark = bench != null && bench.Running;
            if (benchmark || _benchmarkWasRunning)
            {
                if (benchmark)
                {
                    if (!_benchmarkWasRunning) CancelShot();
                    _benchmarkWasRunning = true;
                    if (swipeInput != null) swipeInput.AcceptInput = false;
                    return;
                }
                _benchmarkWasRunning = false;
                if (Rules.Phase != GamePhase.Menu)
                {
                    ApplyLevel(Rules.CurrentLevel);
                    PrepareShot();
                }
            }

            bool dragging = swipeInput != null && swipeInput.IsDragging;
            if (EscapePressed() && !dragging && !_wasDragging) Paused = !_paused;

            if (_paused)
            {
                if (swipeInput != null) swipeInput.AcceptInput = false;
                return;
            }

            _phaseTime += Time.unscaledDeltaTime;
            var session = Rules;
            switch (session.Phase)
            {
                case GamePhase.Menu:
                    if ((autoStart && _phaseTime >= autoStartDelay) || ConfirmPressed()) StartRun();
                    break;

                case GamePhase.LevelIntro:
                    if (_phaseTime >= introSeconds || (_phaseTime > 0.2f && ConfirmPressed())) session.BeginShots();
                    break;

                case GamePhase.Aim:
                    if (swipeInput != null)
                    {
                        bool ready = AimReadyGate == null || AimReadyGate();
                        if (swipeInput.AcceptInput != ready) swipeInput.AcceptInput = ready;
                    }
                    break;

                case GamePhase.RunUp:
                case GamePhase.Flight:
                    if (swipeInput != null && swipeInput.AcceptInput) swipeInput.AcceptInput = false;
                    if (!_shotPending || _phaseTime >= shotSafetySeconds)
                    {
                        // Safety net: never leave the game stuck in a shot (timeout, or a shot cancelled by the benchmark).
                        var outcome = _shotPending && setPieces != null ? setPieces.Tracker.Finish() : ShotOutcome.Wide;
                        if (logEvents) Debug.LogWarning($"[FiFini] Shot not decided (timeout or cancelled); counted as {outcome}.", this);
                        Report(outcome == ShotOutcome.Goal ? ShotOutcome.Wide : outcome);
                    }
                    break;

                case GamePhase.Result:
                    if (_phaseTime >= resultSeconds) session.Continue();
                    break;

                case GamePhase.LevelComplete:
                case GamePhase.LevelFailed:
                    if (_phaseTime >= levelEndSeconds) session.Continue();
                    break;

                case GamePhase.GameOver:
                    if (_phaseTime > 0.5f && ConfirmPressed()) session.Continue();
                    break;
            }
        }

        void LateUpdate() => _wasDragging = swipeInput != null && swipeInput.IsDragging;

        // ======================================================================================================
        // Phases

        void OnPhaseChanged(GamePhase from, GamePhase to)
        {
            if (logEvents) Debug.Log($"[FiFini] Game phase {from} → {to}");
            EnterPhase(to);
        }

        void EnterPhase(GamePhase phase)
        {
            _phaseTime = 0f;
            if (swipeInput != null && phase != GamePhase.Aim) swipeInput.AcceptInput = false;
            switch (phase)
            {
                case GamePhase.Menu:
                    CancelShot();
                    break;
                case GamePhase.LevelIntro:
                    ApplyLevel(Rules.CurrentLevel);
                    PrepareShot();
                    if (logEvents) Debug.Log($"[FiFini] Level {Rules.LevelNumber}/{Rules.Levels.Count}: {Rules.CurrentLevel.Title} — {TargetText()}");
                    break;
                case GamePhase.Aim:
                    // The ball goes back to its spot before the aim camera frames it (instant: no simulation).
                    PrepareShot();
                    break;
            }
        }

        /// <summary>Applies a level to the set piece (type, ball, wall, keeper), the wind and the shot tuning.</summary>
        void ApplyLevel(LevelDefinition level)
        {
            if (level == null) return;
            var host = SimulationHost.Find();
            if (host != null && host.Settings != null)
            {
                LevelShotTuning.ApplySetPiece(host.Settings.SetPiece, level);
                LevelShotTuning.ApplyWind(host.Settings.Wind, level);
            }
            LevelShotTuning.Configure(_mapper, _launchModel, level);
        }

        /// <summary>Ball at rest on the level's spot, actors posed, wall laid out.</summary>
        void PrepareShot()
        {
            _shotPending = false;
            if (setPieces != null) setPieces.PrepareShot();
            else if (ball != null)
            {
                var level = Rules.CurrentLevel;
                float r = ball.Simulator != null ? ball.Simulator.Params.Radius : 0.11f;
                ball.Place(new Vector3(level.BallPosition.X, r, level.BallPosition.Z));
            }
        }

        void CancelShot()
        {
            _shotPending = false;
            if (swipeInput != null) swipeInput.AcceptInput = false;
            if (setPieces != null && setPieces.ShotInProgress) setPieces.PrepareShot();
        }

        // ======================================================================================================
        // Shot

        void OnSwipeCompleted(ShotSwipe swipe)
        {
            if (_paused || Rules.Phase != GamePhase.Aim || _shotPending) return;
            if (setPieces == null || ball == null || ball.Simulator == null)
            {
                Debug.LogError("[FiFini] GameDirector: no SetPieceDirector / ball in the scene; the shot is ignored.", this);
                return;
            }
            swipeInput.AcceptInput = false;

            ShotContext context = swipeInput.BuildContext();
            context.BallPosition = ball.Simulator.State.Position;
            BallParams ballParams = ball.Simulator.Params;
            ShotLaunch launch;
            if (swipeInput.TryGetAimView(out GameCameraPose view, out float aspect))
            {
                // The ball goes where the line ends on the goal and bends as much as the line does.
                DrawnShot shot = _drawnShot.Solve(swipe, view, aspect, context.BallPosition, _mapper, _launchModel, ballParams, MeanWind());
                launch = shot.Launch;
                _lastIntent = shot.Intent;
                if (logEvents)
                    Debug.Log($"[FiFini] Line → target ({shot.Target.X:F2}, {shot.Target.Y:F2}, {shot.Target.Z:F2}) m" +
                              $"{(shot.Reached ? "" : ", out of range")}, bend {shot.DrawnBulge:F3} drawn / {shot.FlightBulge:F3} flown");
            }
            else
            {
                _lastIntent = _mapper.Map(swipe, context);
                launch = _launchModel.ToLaunch(_lastIntent, context, ballParams);
            }

            if (logEvents)
                Debug.Log($"[FiFini] Swipe → power {_lastIntent.Power:F2}, curve {_lastIntent.Curve:+0.00;-0.00}, lift {_lastIntent.Lift:F2}; " +
                          $"launch {launch.Velocity.Length():F1} m/s, spin {launch.AngularVelocity.Length():F0} rad/s");

            _shotPending = true;
            Rules.SetShotPhase(GamePhase.RunUp);
            if (!setPieces.PlayShot(launch))
            {
                // The set piece could not start (should not happen): the safety net in Update counts it as a miss.
                Debug.LogWarning("[FiFini] GameDirector: the set piece refused the shot.", this);
                _shotPending = false;
                setPieces.PrepareShot();
            }
        }

        /// <summary>Mean wind of the level (no gusts), m/s.</summary>
        static System.Numerics.Vector3 MeanWind()
        {
            var host = SimulationHost.Find();
            var wind = host != null && host.Settings != null ? host.Settings.Wind : null;
            return wind != null ? Fifini.Core.Math.VectorUtil.HeadingToDirection(wind.DirectionDegrees) * wind.Speed : System.Numerics.Vector3.Zero;
        }

        void OnBallLaunched(float time)
        {
            if (_shotPending) Rules.SetShotPhase(GamePhase.Flight);
        }

        void OnShotDecided(ShotOutcome outcome)
        {
            if (_shotPending) Report(outcome);
        }

        void Report(ShotOutcome outcome)
        {
            _shotPending = false;
            ShotResult result;
            if (outcome == ShotOutcome.Goal)
            {
                var tracker = setPieces != null ? setPieces.Tracker : null;
                float r = ball != null && ball.Simulator != null ? ball.Simulator.Params.Radius : 0.11f;
                var point = tracker != null && tracker.CrossedGoalLine ? tracker.GoalLinePoint : System.Numerics.Vector3.Zero;
                result = ShotResult.Goal(GoalZone.ToGoalMouthUv(point, r));
            }
            else result = ShotResult.Miss(outcome == ShotOutcome.None ? ShotOutcome.Wide : outcome);
            Rules.ReportShot(result);
        }

        // ======================================================================================================
        // Session events (logging)

        void OnShotResolved(ShotResult result)
        {
            _lastResult = result;
            _haveResult = true;
            if (!logEvents) return;
            string where = result.IsGoal ? $" at uv ({result.GoalMouthUv.X:F2}, {result.GoalMouthUv.Y:F2})" +
                                           (GameSession.CountsForTarget(Rules.CurrentLevel, result) ? "" : " — outside the target zone")
                                         : "";
            Debug.Log($"[FiFini] Shot {Rules.ShotsTaken}/{Rules.CurrentLevel.ShotsAllowed}: {result.Outcome.ToString().ToUpperInvariant()}{where}. " +
                      $"Target {Rules.TargetGoals}/{Rules.CurrentLevel.Target.GoalsNeeded}, goals {Rules.Goals}, lives {Rules.Lives}");
        }

        void OnLevelCompleted(int level)
        {
            if (logEvents) Debug.Log($"[FiFini] Level {level + 1} complete!");
        }

        void OnLevelFailed(int level, int livesLeft)
        {
            if (logEvents) Debug.Log($"[FiFini] Level {level + 1} failed — lives left: {livesLeft}");
        }

        void OnGameOver(int goals)
        {
            if (logEvents)
                Debug.Log($"[FiFini] {(Rules.RunCompleted ? "Run complete" : "Game over")} — total goals: {goals}. Press Space / Enter / click for a new run.");
        }

        // ======================================================================================================
        // Debug readout (until the Phase 3 HUD)

        string TargetText()
        {
            var level = Rules.CurrentLevel;
            string zone = level.Target.Zone != null ? " (zone)" : "";
            return $"{level.Target.GoalsNeeded}/{level.ShotsAllowed} goals{zone}";
        }

        GUIStyle _style;

        void OnGUI()
        {
            if (!showDebugReadout || _session == null) return;
            var s = _session;
            var level = s.CurrentLevel;
            string zone = level.Target.Zone != null ? " (zone)" : "";
            string text =
                $"Level {s.LevelNumber}/{s.Levels.Count}: {level.Title}\n" +
                $"Target {s.TargetGoals}/{level.Target.GoalsNeeded} goals{zone}\n" +
                $"Shots left {s.ShotsLeft}   Lives {s.Lives}   Goals {s.Goals}\n" +
                $"{s.Phase}{(_paused ? " (paused)" : "")}" +
                (s.Phase == GamePhase.Result && _haveResult ? $" — {_lastResult.Outcome.ToString().ToUpperInvariant()}" : "") +
                (s.Phase == GamePhase.GameOver ? " — click / Space" : "");
            if (_style == null)
                _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperRight, fontSize = 13 };
            const float w = 320f, h = 72f;
            var rect = new Rect(Screen.width - w - 10f, 10f, w, h);
            var shadow = new Rect(rect.x + 1f, rect.y + 1f, w, h);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(shadow, text, _style);
            GUI.color = old;
            GUI.Label(rect, text, _style);
        }

        // ======================================================================================================
        // Input (Input System; legacy Input Manager as a fallback, like the other input helpers)

        static bool EscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null) return kb.escapeKey.wasPressedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetKeyDown(KeyCode.Escape);
#else
            return false;
#endif
        }

        /// <summary>Space, Enter or (when <see cref="clickToConfirm"/>) a left click.</summary>
        bool ConfirmPressed() => ConfirmPressed(clickToConfirm);

        static bool ConfirmPressed(bool withClick)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb != null || mouse != null)
                return (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
                       || (withClick && mouse != null && mouse.leftButton.wasPressedThisFrame);
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetKeyDown(KeyCode.Space) || UnityEngine.Input.GetKeyDown(KeyCode.Return) ||
                   UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter) || (withClick && UnityEngine.Input.GetMouseButtonDown(0));
#else
            return false;
#endif
        }
    }
}
