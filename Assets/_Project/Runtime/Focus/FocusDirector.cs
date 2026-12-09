using System;
using System.Collections.Generic;
using Fifini.Core.Ball;
using Fifini.Core.Focus;
using Fifini.Core.Settings;
using Fifini.Runtime.Cloth;
using Fifini.Runtime.Grass;
using Fifini.Runtime.Replay;
using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.Focus
{
    /// <summary>
    /// C3 · focus modes (PLAN step 49). Watches <see cref="SimSettings.Focus"/> (written by the UI dropdown) and, per
    /// focus:
    /// <list type="bullet">
    /// <item>activates that focus's Cinemachine camera in the <see cref="CameraRig"/> ("Focus · Flag", ...); Full view
    /// goes back to the camera that was active before (Broadcast if none);</item>
    /// <item>adds the focus's debug overlays to <see cref="SimSettings.Overlays"/> and restores the user's own choice
    /// when leaving (<see cref="FocusOverlayState"/>);</item>
    /// <item>optionally lowers <see cref="SimSettings.TimeScale"/> for close-ups (never <c>Time.timeScale</c>).</item>
    /// </list>
    /// Each focus camera follows / looks at an aim transform that this component moves every frame with the framing
    /// math in <see cref="FocusFraming"/> (the transform never rotates, so the follow offset is in world space).
    /// Picking a rig camera by key (1..9) also works: a focus camera sets the matching focus, any other camera returns
    /// to Full view. Camera motion uses real (unscaled) time, so it keeps moving in slow motion and during replay.
    /// </summary>
    [DefaultExecutionOrder(200)]   // after BallComponent / cloth have moved their transforms
    [DisallowMultipleComponent]
    public sealed class FocusDirector : MonoBehaviour
    {
        [Serializable]
        public sealed class Slot
        {
            public FocusTarget target;
            public CinemachineCamera camera;
            [Tooltip("Transform the camera follows and looks at; moved by the director every frame.")]
            public Transform aim;

            [NonSerialized] public CinemachineFollow follow;
            [NonSerialized] public bool followLookedUp;
        }

        [SerializeField] List<Slot> slots = new List<Slot>();

        [Tooltip("Camera used when leaving a focus if no other camera was active before.")]
        [SerializeField] string fallbackCamera = "Broadcast";

        [Tooltip("Lower SimSettings.TimeScale for close-ups (Net, Ball). Restored when leaving unless you changed it.")]
        [SerializeField] bool slowMotionCloseUps = true;

        [Header("Framing")]
        [SerializeField] float flagOrbitDegreesPerSecond = 14f;
        [SerializeField] float aimSmoothTime = 0.15f;
        [Tooltip("How fast the ball chase camera turns toward the ball's direction of travel (1/s).")]
        [SerializeField] float chaseTurnRate = 2.5f;
        [SerializeField] float ballLookAheadSeconds = 0.25f;

        [Header("Targets (found automatically if empty)")]
        [Tooltip("Optional override for the kicking player. If empty (or inactive), the kicker of C2's SetPieceDirector " +
                 "is used, then an active GameObject named \"Kicker\". Until one exists, the Player focus frames the " +
                 "ball / penalty spot.")]
        [SerializeField] Transform kicker;

        public static FocusDirector Instance { get; private set; }

        /// <summary>The focus currently applied (may lag <see cref="SimSettings.Focus"/> by one frame).</summary>
        public FocusTarget Applied { get; private set; } = FocusTarget.Full;

        /// <summary>Raised after a focus was applied (camera, overlays and time scale switched).</summary>
        public event Action<FocusTarget> FocusApplied;

        /// <summary>The kicker the Player focus frames right now (null if none is usable). See <see cref="FocusKickerLocator"/>.</summary>
        public Transform Kicker => _kicker;

        /// <summary>Where <see cref="Kicker"/> came from ("override", "set-piece director", "by name") or null.</summary>
        public string KickerSource => _kickerLocator.Source;

        /// <summary>Explicit kicker that wins over the automatic lookup while it is active.</summary>
        public Transform KickerOverride
        {
            get => kicker;
            set { kicker = value; ResolveKicker(); }
        }
        public BallComponent Ball { get; private set; }
        public CornerFlagCloth Flag { get; private set; }
        public GoalNetCloth Net { get; private set; }
        public GrassSystem Grass { get; private set; }

        public void AddSlot(FocusTarget target, CinemachineCamera cam, Transform aim) =>
            slots.Add(new Slot { target = target, camera = cam, aim = aim });

        readonly FocusOverlayState _overlays = new FocusOverlayState();
        readonly FocusTimeScaleState _timeScale = new FocusTimeScaleState();
        readonly FocusKickerLocator _kickerLocator = new FocusKickerLocator();
        Transform _kicker;

        CameraRig _rig;
        ReplayController _replay;
        string _previousCamera;
        bool _switching;
        float _nextSearch;
        float _orbitTime;
        NVector3 _chaseDir = new NVector3(0f, 0f, -1f);
        Vector3 _aimVelocity;
        Vector3 _landing = new Vector3(0f, 0f, 11f);
        float _nextLandingUpdate;
        bool _snapNext;

        static SimSettings Settings
        {
            get
            {
                var host = SimulationHost.Instance;
                return host != null ? host.Settings : null;
            }
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable() => FindTargets(true);

        void OnDisable()
        {
            if (_rig != null) _rig.ActiveCameraChanged -= OnActiveCameraChanged;
            _rig = null;
            if (_replay != null) _replay.ReplayStateChanged -= OnReplayStateChanged;
            _replay = null;
            // Give the user's overlays / slow-motion back if the director goes away mid-focus.
            var s = Settings;
            if (s != null && Applied != FocusTarget.Full)
            {
                s.Overlays = _overlays.Leave(s.Overlays);
                s.TimeScale = _timeScale.Leave(s.TimeScale);
            }
            Applied = FocusTarget.Full;
        }

        void Update()
        {
            var s = Settings;
            if (s == null) return;
            HookRig();
            HookReplay();
            if (Time.unscaledTime >= _nextSearch) FindTargets(false);

            // Keep overlay changes the user makes while a focus is active.
            if (_overlays.Active) s.Overlays = _overlays.Sync(s.Overlays);

            if (s.Focus != Applied) Apply(s, s.Focus);
        }

        void LateUpdate()
        {
            if (Applied == FocusTarget.Full) return;
            float dt = Time.unscaledDeltaTime;
            _orbitTime += dt;
            var slot = GetSlot(Applied);
            if (slot == null || slot.aim == null || slot.camera == null) return;

            var shot = ComputeShot(Applied, dt);
            Vector3 look = shot.LookAt.ToUnity();
            if (_snapNext)
            {
                slot.aim.position = look;
                _aimVelocity = Vector3.zero;
                _snapNext = false;
            }
            else
            {
                slot.aim.position = Vector3.SmoothDamp(slot.aim.position, look, ref _aimVelocity, aimSmoothTime,
                    Mathf.Infinity, Mathf.Max(1e-4f, dt));
            }
            slot.aim.rotation = Quaternion.identity;

            if (!slot.followLookedUp)
            {
                slot.follow = slot.camera.GetComponent<CinemachineFollow>();
                slot.followLookedUp = true;
            }
            if (slot.follow != null) slot.follow.FollowOffset = shot.Offset.ToUnity();
        }

        // ---------- switching ----------

        void Apply(SimSettings s, FocusTarget target)
        {
            var profile = FocusProfiles.Get(target);

            if (target == FocusTarget.Full)
            {
                s.Overlays = _overlays.Leave(s.Overlays);
                if (slowMotionCloseUps) s.TimeScale = _timeScale.Leave(s.TimeScale);
            }
            else
            {
                s.Overlays = _overlays.Enter(s.Overlays, profile.Overlays);
                if (slowMotionCloseUps) s.TimeScale = _timeScale.Enter(s.TimeScale, profile.TimeScale);
            }

            Applied = target;
            ActivateCamera(target, profile);
            FocusApplied?.Invoke(target);
        }

        void ActivateCamera(FocusTarget target, FocusProfile profile)
        {
            if (_rig == null) return;
            _switching = true;
            try
            {
                if (target == FocusTarget.Full)
                {
                    if (!(_previousCamera != null && _rig.Activate(_previousCamera)) && !_rig.Activate(fallbackCamera))
                        _rig.Activate(0);
                    return;
                }

                string current = _rig.ActiveName;
                if (current != null && !FocusProfiles.IsFocusCamera(current)) _previousCamera = current;
                _snapNext = true;
                _chaseDir = new NVector3(0f, 0f, -1f);
                LateUpdate();   // place the aim before the brain blends to the camera
                if (!_rig.Activate(profile.CameraName))
                    Debug.LogWarning($"[FiFini] Focus camera \"{profile.CameraName}\" is not in the CameraRig. " +
                                     "Run FiFini ▸ Build Scene again.", this);
            }
            finally
            {
                _switching = false;
            }
        }

        void HookRig()
        {
            var rig = CameraRig.Instance;
            if (rig == _rig) return;
            if (_rig != null) _rig.ActiveCameraChanged -= OnActiveCameraChanged;
            _rig = rig;
            if (_rig == null) return;
            _rig.ActiveCameraChanged += OnActiveCameraChanged;
            // The rig may have been found after a focus was applied: switch its camera now.
            if (Applied != FocusTarget.Full) ActivateCamera(Applied, FocusProfiles.Get(Applied));
        }

        void HookReplay()
        {
            var replay = ReplayController.Instance;
            if (replay == _replay) return;
            if (_replay != null) _replay.ReplayStateChanged -= OnReplayStateChanged;
            _replay = replay;
            if (_replay != null) _replay.ReplayStateChanged += OnReplayStateChanged;
        }

        void OnReplayStateChanged(bool inReplay)
        {
            // The ball jumps to the replay start: re-place the aim instead of sweeping across the pitch.
            _snapNext = true;
            _nextLandingUpdate = 0f;
        }

        void OnActiveCameraChanged(int index, string cameraName)
        {
            if (_switching) return;
            var s = Settings;
            if (s == null) return;
            if (FocusProfiles.TryGetByCameraName(cameraName, out var target))
            {
                s.Focus = target;   // a focus camera picked by key: switch overlays etc. too
            }
            else
            {
                _previousCamera = cameraName;
                s.Focus = FocusTarget.Full;   // any other camera: leave the focus
            }
        }

        Slot GetSlot(FocusTarget target)
        {
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] != null && slots[i].target == target) return slots[i];
            return null;
        }

        // ---------- targets ----------

        void FindTargets(bool force)
        {
            _nextSearch = Time.unscaledTime + 1f;
            if (force || Ball == null) Ball = FindFirstObjectByType<BallComponent>();
            if (force || Flag == null) Flag = FindFirstObjectByType<CornerFlagCloth>();
            if (force || Net == null) Net = FindFirstObjectByType<GoalNetCloth>();
            if (force || Grass == null) Grass = FindFirstObjectByType<GrassSystem>();
            ResolveKicker();
        }

        void ResolveKicker() => _kicker = _kickerLocator.Find(kicker);

        NVector3 BallPosition()
        {
            if (Ball != null) return Ball.transform.position.ToNumerics();
            return Fifini.Core.SetPieces.PitchGeometry.PenaltySpot + new NVector3(0f, 0.11f, 0f);
        }

        NVector3 BallVelocity()
        {
            var sim = Ball != null ? Ball.Simulator : null;
            return sim != null ? sim.State.Velocity : NVector3.Zero;
        }

        FocusShot ComputeShot(FocusTarget target, float dt)
        {
            switch (target)
            {
                case FocusTarget.Flag:
                    return FocusFraming.FlagOrbit(FlagCentre(),
                        FocusFraming.OrbitAngle(_orbitTime, flagOrbitDegreesPerSecond, 200f));

                case FocusTarget.Net:
                    return FocusFraming.NetBulge(BallPosition());

                case FocusTarget.Ball:
                {
                    var v = BallVelocity();
                    float blend = 1f - Mathf.Exp(-chaseTurnRate * dt);
                    _chaseDir = _snapNext && v.Length() > 1f
                        ? FocusFraming.ChaseDirection(_chaseDir, v, 1f)
                        : FocusFraming.ChaseDirection(_chaseDir, v, blend);
                    return FocusFraming.BallChase(BallPosition(), v, _chaseDir, ballLookAheadSeconds);
                }

                case FocusTarget.Player:
                    // A kicker that was deactivated (e.g. C2's placeholder when C1's player arrives) is dropped at once.
                    if (_kicker != null && !FocusKickerLocator.IsUsable(_kicker)) ResolveKicker();
                    if (_kicker != null)
                        return FocusFraming.PlayerMid(_kicker.position.ToNumerics(), _kicker.forward.ToNumerics());
                    // No kicker yet (C1): frame the ball / penalty spot as if a player stood there facing the goal.
                    var feet = BallPosition();
                    feet.Y = 0f;
                    return FocusFraming.PlayerMid(feet + new NVector3(0f, 0f, 0.6f), new NVector3(0f, 0f, -1f));

                case FocusTarget.Grass:
                    UpdateLanding();
                    return FocusFraming.GrassLow(_landing.ToNumerics(), new NVector3(1f, 0f, 0.6f));

                default:
                    return new FocusShot(new NVector3(0f, 10f, 30f), BallPosition());
            }
        }

        NVector3 FlagCentre()
        {
            var cloth = Flag != null ? Flag.Cloth : null;
            if (cloth != null && cloth.ParticleCount > 0)
            {
                var sum = NVector3.Zero;
                var p = cloth.Positions;
                for (int i = 0; i < p.Length; i++) sum += p[i];
                return sum / p.Length;
            }
            if (Flag != null) return (Flag.transform.position + Vector3.up * (Flag.PoleHeight - 0.2f)).ToNumerics();
            return Fifini.Core.SetPieces.PitchGeometry.CornerPositiveX + new NVector3(0f, 1.3f, 0f);
        }

        void UpdateLanding()
        {
            if (Time.unscaledTime < _nextLandingUpdate && !_snapNext) return;
            _nextLandingUpdate = Time.unscaledTime + 0.2f;
            var sim = Ball != null ? Ball.Simulator : null;
            var pos = BallPosition();
            if (sim == null || sim.OnGround || sim.State.Velocity.Length() < 1f || sim.Params == null || sim.Environment == null)
            {
                _landing = pos.ToUnity();   // at rest or rolling: look where the ball is
                return;
            }
            List<NVector3> path = BallSimulator.Predict(sim.State, sim.Params, sim.Environment, Ball.SimTime, 4f,
                1f / 60f, sim.GroundHeight);
            _landing = FocusFraming.LandingPoint(path, sim.GroundHeight, sim.Params.Radius, pos).ToUnity();
        }
    }
}
