using Fifini.Core.Game;
using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.Game
{
    /// <summary>
    /// G2d: picks and places the game cameras of the <see cref="CameraRig"/> from the <see cref="IGameSession"/>
    /// events (no polling of game state):
    /// <list type="bullet">
    /// <item>Menu, LevelIntro, LevelComplete, LevelFailed, GameOver → Overview (slow swing around the goal end).</item>
    /// <item>Aim, RunUp → Aim: static, behind the ball on the goal → ball line, re-framed every time Aim starts
    /// (<see cref="GameCameraFraming.LevelAimPose"/>). Cut when the next shot is set up, short blend from the Overview.
    /// In a free kick it can be moved sideways around the ball: A / D or the arrow keys, or drag with the mouse anywhere but
    /// on the ball (<see cref="GameCameraFraming.FreeKickAimPose"/>). The drawn line is read through the camera as it is, so
    /// aiming works from every side.</item>
    /// <item>Flight → Flight: follows the ball with smoothing, never nearer the goal line than 2 m.</item>
    /// <item>Result → Goal (behind the net, side of the entry point) if the shot was a goal, otherwise stays on Flight.</item>
    /// </list>
    /// The director (<see cref="GameDirectorLocator"/>) may appear after this component, be replaced or disappear.
    /// Camera motion is presentation, not simulation: it uses real (unscaled) time; the ball is read from its
    /// simulator, interpolated like <see cref="BallComponent"/> renders it.
    /// </summary>
    [DefaultExecutionOrder(-50)] // before the CinemachineBrain reads the camera transforms in LateUpdate
    [DisallowMultipleComponent]
    public sealed class GameCameraDirector : MonoBehaviour
    {
        enum Shot { None, Overview, Aim, Flight, Goal }

        [SerializeField] CameraRig rig;
        [Tooltip("Default: the BallComponent in the scene (found at runtime).")]
        [SerializeField] BallComponent ball;

        [Header("Aim")]
        [SerializeField] float aimDistance = 3.2f;
        [SerializeField] float aimHeight = 1.8f;
        [SerializeField] float aimFov = 45f;
        [Tooltip("Re-frame the aim camera if the resting ball is this far from where it was framed, m.")]
        [SerializeField] float reframeDistance = 0.3f;

        [Header("Free kick: move the view sideways")]
        [Tooltip("Degrees per second with A / D or the arrow keys.")]
        [SerializeField] float panKeySpeed = 45f;
        [Tooltip("Degrees for a mouse drag of one screen height.")]
        [SerializeField] float panDragDegrees = 60f;
        [SerializeField] float panSmooth = 0.1f;

        [Header("Flight")]
        [SerializeField] float flightDistance = 5.5f;
        [SerializeField] float flightHeight = 2.6f;
        [SerializeField] float flightFov = 50f;
        [Tooltip("Smoothing of the flight camera position, s (removes bounce jitter).")]
        [SerializeField] float flightPositionSmooth = 0.25f;
        [Tooltip("Smoothing of the point the flight camera looks at, s.")]
        [SerializeField] float flightLookSmooth = 0.12f;

        [Header("Blends (s, ease in/out)")]
        [SerializeField] float aimToFlightBlend = 0.45f;
        [SerializeField] float toGoalBlend = 0.5f;
        [SerializeField] float overviewToAimBlend = 0.6f;
        [SerializeField] float toOverviewBlend = 1.0f;

        readonly GameCameraSettings _settings = new GameCameraSettings();
        GameCameraBounds _bounds;

        IGameDirector _director;
        IGameSession _session;
        bool _subscribed;

        Shot _shot = Shot.None;
        bool _lastWasGoal;
        ShotResult _lastResult;
        Vector3 _aimBall;
        float _aimSettledAt;

        Vector3 _flightAxis = Vector3.back;
        Vector3 _flightPos, _flightPosVel, _flightLook, _flightLookVel;

        float _pan, _panTarget, _panVel;   // degrees, + = camera to the kicker's right
        bool _panDragging;
        float _panPointerX;

        SwipeShotInput _swipe;
        float _nextBallSearch;

        public static GameCameraDirector Instance { get; private set; }

        /// <summary>Name of the live rig camera (<see cref="CameraRig.Aim"/> …), null before the first switch.</summary>
        public string ActiveCamera => _shot == Shot.None ? null : Name(_shot);

        /// <summary>True when the Aim camera is live and its blend in has finished: the swipe context
        /// (<see cref="SwipeShotInput.BuildContext"/>) is stable. The director may gate input on it.</summary>
        public bool AimSettled => _shot == Shot.Aim && Time.unscaledTime >= _aimSettledAt
                                  && Mathf.Abs(_pan - _panTarget) < 0.3f;

        public GameCameraSettings Settings => _settings;

        void Awake()
        {
            if (rig == null) rig = GetComponent<CameraRig>();
            if (rig == null) rig = CameraRig.Instance;
            _bounds = GameCameraBounds.ForStadium(StadiumLayout.BoardOffsetSide - 0.6f, StadiumLayout.BoardOffsetEnd - 0.6f,
                30f, StadiumLayout.PitchLength);
            ApplyInspectorSettings();
        }

        void OnValidate() => ApplyInspectorSettings();

        void ApplyInspectorSettings()
        {
            _settings.AimDistance = aimDistance;
            _settings.AimHeight = aimHeight;
            _settings.AimVerticalFov = aimFov;
            _settings.FlightDistance = flightDistance;
            _settings.FlightHeight = flightHeight;
            _settings.FlightVerticalFov = flightFov;
        }

        void OnEnable()
        {
            if (Instance == null) Instance = this;
            // Swipes are accepted only once the aim camera has settled (no shot during the blend from the overview).
            if (Instance == this) GameDirector.AimReadyGate = AimGate;
            GameDirectorLocator.Changed += OnDirectorChanged;
            Bind(GameDirectorLocator.Current);
        }

        void OnDisable()
        {
            GameDirectorLocator.Changed -= OnDirectorChanged;
            Unsubscribe();
            _director = null;
            _session = null;
            if (Instance == this)
            {
                Instance = null;
                if (GameDirector.AimReadyGate == (System.Func<bool>)AimGate) GameDirector.AimReadyGate = null;
            }
        }

        static bool AimGate() => Instance == null || Instance.AimSettled;

        void OnDirectorChanged(IGameDirector director) => Bind(director);

        void Bind(IGameDirector director)
        {
            Unsubscribe();
            _director = director;
            _session = director?.Session;
            if (_session != null)
            {
                _session.PhaseChanged += OnPhaseChanged;
                _session.ShotResolved += OnShotResolved;
                _subscribed = true;
                ApplyPhase(_session.Phase, instant: true);
            }
            else
            {
                ShowOverview(instant: true);
            }
        }

        void Unsubscribe()
        {
            if (_subscribed && _session != null)
            {
                _session.PhaseChanged -= OnPhaseChanged;
                _session.ShotResolved -= OnShotResolved;
            }
            _subscribed = false;
        }

        void OnPhaseChanged(GamePhase from, GamePhase to) => ApplyPhase(to, instant: false);

        // GameSession raises PhaseChanged(Result) before ShotResolved: switch to the goal camera here as well.
        void OnShotResolved(ShotResult result)
        {
            _lastResult = result;
            _lastWasGoal = result.IsGoal;
            if (_session != null && _session.Phase == GamePhase.Result && result.IsGoal && _shot != Shot.Goal) ShowGoal();
        }

        void ApplyPhase(GamePhase phase, bool instant)
        {
            switch (phase)
            {
                case GamePhase.Aim:
                    _lastWasGoal = false;
                    ShowAim(instant || _shot != Shot.Overview ? 0f : overviewToAimBlend);
                    break;
                case GamePhase.RunUp:
                    if (_shot != Shot.Aim) ShowAim(0f);
                    break;
                case GamePhase.Flight:
                    _lastWasGoal = false;
                    ShowFlight(instant ? 0f : aimToFlightBlend);
                    break;
                case GamePhase.Result:
                    if (_lastWasGoal) ShowGoal();
                    else if (_shot == Shot.None || _shot == Shot.Overview) ShowFlight(instant ? 0f : aimToFlightBlend);
                    break;
                default: // Menu, LevelIntro, LevelComplete, LevelFailed, GameOver
                    _lastWasGoal = false;
                    _pan = _panTarget = _panVel = 0f;   // the side is kept between the shots of a level only
                    ShowOverview(instant);
                    break;
            }
        }

        // ------------------------------------------------------------------------------------------------------
        // Shots

        void ShowOverview(bool instant)
        {
            PlaceOverview();
            Switch(Shot.Overview, instant || _shot == Shot.None ? 0f : toOverviewBlend);
        }

        void ShowAim(float blend)
        {
            FrameAim(CurrentAimBall());
            Switch(Shot.Aim, blend);
            _aimSettledAt = Time.unscaledTime + blend;
        }

        void ShowFlight(float blend)
        {
            Vector3 b = BallPosition(out _);
            Vector3 axis = ToUnity(GameCameraFraming.AimAxis(ToNumerics(_shot == Shot.Aim ? _aimBall : b)));
            _flightAxis = axis;
            var pose = GameCameraFraming.FlightPose(ToNumerics(b), ToNumerics(axis), _settings, _bounds);
            _flightPos = ToUnity(pose.Position);
            _flightLook = ToUnity(pose.LookPoint);
            _flightPosVel = Vector3.zero;
            _flightLookVel = Vector3.zero;
            Place(Cam(Shot.Flight), _flightPos, _flightLook, pose.VerticalFov, warp: true);
            Switch(Shot.Flight, blend);
        }

        void ShowGoal()
        {
            var pose = GameCameraFraming.GoalPose(_lastResult.GoalMouthUv, _settings, _bounds);
            Place(Cam(Shot.Goal), ToUnity(pose.Position), ToUnity(pose.LookPoint), pose.VerticalFov, warp: true);
            Switch(Shot.Goal, toGoalBlend);
        }

        void Switch(Shot shot, float blend)
        {
            _shot = shot;
            if (rig == null) return;
            var def = blend <= 0.001f
                ? new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f)
                : new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, blend);
            rig.Activate(Name(shot), def);
        }

        void FrameAim(Vector3 ballPos)
        {
            _aimBall = ballPos;
            var pose = GameCameraFraming.LevelAimPose(_session?.CurrentLevel, ToNumerics(ballPos), _pan, _settings, _bounds);
            Vector3 pos = ToUnity(pose.Position);
            Place(Cam(Shot.Aim), pos, pos + ToUnity(pose.Forward) * 10f, pose.VerticalFov, warp: true);
        }

        void PlaceOverview()
        {
            var pose = GameCameraFraming.OverviewPose(Time.unscaledTime, _settings, _bounds);
            Place(Cam(Shot.Overview), ToUnity(pose.Position), ToUnity(pose.LookPoint), pose.VerticalFov, warp: false);
        }

        // ------------------------------------------------------------------------------------------------------
        // Per frame

        void LateUpdate()
        {
            // The director may create its session late, or be destroyed without clearing the locator.
            if (_director is UnityEngine.Object unityObject && unityObject == null) Bind(null);
            else if (_director != null && !ReferenceEquals(_director.Session, _session)) Bind(_director);

            switch (_shot)
            {
                case Shot.Overview:
                    PlaceOverview();
                    break;
                case Shot.Aim:
                    UpdatePan();
                    ReframeIfBallMoved();
                    break;
                case Shot.Flight:
                    UpdateFlight();
                    break;
            }
        }

        void UpdatePan()
        {
            if (_session == null || _session.Phase != GamePhase.Aim || (_director != null && _director.Paused)
                || _session.CurrentLevel == null || _session.CurrentLevel.Type != Fifini.Core.SetPieces.SetPieceType.FreeKick)
            {
                _panDragging = false;
                return;
            }
            if (_swipe == null) _swipe = FindAnyObjectByType<SwipeShotInput>();
            if (_swipe != null && _swipe.IsDragging)
            {
                // Never move under a line being drawn.
                _panDragging = false;
                _panTarget = _pan;
                _panVel = 0f;
                return;
            }

            float dt = Time.unscaledDeltaTime;
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.aKey.isPressed || keys.leftArrowKey.isPressed) _panTarget -= panKeySpeed * dt;
                if (keys.dKey.isPressed || keys.rightArrowKey.isPressed) _panTarget += panKeySpeed * dt;
            }
            var pointer = Pointer.current;
            if (pointer != null)
            {
                Vector2 at = pointer.position.ReadValue();
                if (pointer.press.wasPressedThisFrame && (_swipe == null || !_swipe.IsOnBall(at)))
                {
                    _panDragging = true;
                    _panPointerX = at.x;
                }
                else if (!pointer.press.isPressed) _panDragging = false;
                if (_panDragging)
                {
                    // The picture follows the pointer.
                    _panTarget -= (at.x - _panPointerX) / Mathf.Max(1, Screen.height) * panDragDegrees;
                    _panPointerX = at.x;
                }
            }
            _panTarget = Mathf.Clamp(_panTarget, -_settings.FreeKickMaxPan, _settings.FreeKickMaxPan);

            float before = _pan;
            _pan = Mathf.SmoothDamp(_pan, _panTarget, ref _panVel, panSmooth, Mathf.Infinity, dt);
            if (Mathf.Abs(_pan - _panTarget) < 0.02f) { _pan = _panTarget; _panVel = 0f; }
            if (_pan != before) FrameAim(_aimBall);
        }

        // The director may place the ball after announcing Aim: follow it while it rests, never during a swipe.
        void ReframeIfBallMoved()
        {
            if (_session == null || _session.Phase != GamePhase.Aim) return;
            Vector3 b = BallPosition(out float speed);
            if (speed > 0.05f) return;
            Vector3 delta = b - _aimBall;
            delta.y = 0f;
            if (delta.magnitude <= reframeDistance) return;
            if (_swipe == null) _swipe = FindAnyObjectByType<SwipeShotInput>();
            if (_swipe != null && _swipe.IsDragging) return;
            FrameAim(b);
        }

        void UpdateFlight()
        {
            float dt = Time.unscaledDeltaTime;
            Vector3 b = BallPosition(out _);
            var pose = GameCameraFraming.FlightPose(ToNumerics(b), ToNumerics(_flightAxis), _settings, _bounds);
            _flightPos = Vector3.SmoothDamp(_flightPos, ToUnity(pose.Position), ref _flightPosVel, flightPositionSmooth, Mathf.Infinity, dt);
            _flightLook = Vector3.SmoothDamp(_flightLook, ToUnity(pose.LookPoint), ref _flightLookVel, flightLookSmooth, Mathf.Infinity, dt);
            // Smoothing must not drag the camera into the net.
            _flightPos.z = Mathf.Max(_flightPos.z, _settings.FlightMinZ);
            Place(Cam(Shot.Flight), _flightPos, _flightLook, pose.VerticalFov, warp: false);
        }

        // ------------------------------------------------------------------------------------------------------
        // Helpers

        Vector3 CurrentAimBall()
        {
            var level = _session?.CurrentLevel;
            if (level != null) return ToUnity(level.BallPosition);
            return BallPosition(out _);
        }

        /// <summary>Ball centre interpolated between the last two simulation steps (as rendered).</summary>
        Vector3 BallPosition(out float speed)
        {
            speed = 0f;
            if (ball == null && Time.unscaledTime >= _nextBallSearch)
            {
                _nextBallSearch = Time.unscaledTime + 1f;
                ball = FindAnyObjectByType<BallComponent>();
            }
            if (ball == null || ball.Simulator == null) return _aimBall;
            var sim = ball.Simulator;
            var host = SimulationHost.Instance;
            float alpha = host != null && host.Clock != null ? Mathf.Clamp01(host.Clock.Alpha) : 1f;
            speed = sim.State.Velocity.Length();
            return Vector3.Lerp(ToUnity(sim.PreviousState.Position), ToUnity(sim.State.Position), alpha);
        }

        CinemachineCamera Cam(Shot shot) => rig != null ? rig.Get(Name(shot)) : null;

        static string Name(Shot shot)
        {
            switch (shot)
            {
                case Shot.Aim: return CameraRig.Aim;
                case Shot.Flight: return CameraRig.Flight;
                case Shot.Goal: return CameraRig.Goal;
                default: return CameraRig.Overview;
            }
        }

        static void Place(CinemachineCamera cam, Vector3 position, Vector3 lookPoint, float fov, bool warp)
        {
            if (cam == null) return;
            Vector3 forward = lookPoint - position;
            Quaternion rotation = forward.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(forward, Vector3.up) : cam.transform.rotation;
            cam.transform.SetPositionAndRotation(position, rotation);
            var lens = cam.Lens;
            if (!Mathf.Approximately(lens.FieldOfView, fov))
            {
                lens.FieldOfView = fov;
                cam.Lens = lens;
            }
            if (warp) cam.PreviousStateIsValid = false;
        }

        static Vector3 ToUnity(NVector3 v) => new Vector3(v.X, v.Y, v.Z);
        static NVector3 ToNumerics(Vector3 v) => new NVector3(v.x, v.y, v.z);
    }
}
