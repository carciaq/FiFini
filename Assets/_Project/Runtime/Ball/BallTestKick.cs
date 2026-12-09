using Fifini.Core.Ball;
using Fifini.Core.SetPieces;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime
{
    /// <summary>
    /// TEMPORARY test harness (until the set-piece sequence of C2 drives the ball):
    /// <b>K</b> puts the ball back on its start spot, picks a random point in the goal mouth and a random curl, solves
    /// the shot with drag, Magnus and wind, and kicks. <b>R</b> resets the ball. <b>O</b> cycles the ball overlays.
    /// Uses the Input System when it is the active input handler, the legacy Input Manager otherwise.
    /// </summary>
    [RequireComponent(typeof(BallComponent))]
    public sealed class BallTestKick : MonoBehaviour
    {
        [SerializeField] BallComponent ball;
        [Tooltip("Launch speed, m/s.")]
        [SerializeField] Vector2 speedRange = new Vector2(22f, 28f);
        [Tooltip("Maximum |side spin|, rad/s (≈ 8 rev/s for a strong curler).")]
        [SerializeField] float maxSideSpin = 45f;
        [SerializeField] float maxTopSpin = 10f;
        [Tooltip("Log every solve to the Console.")]
        [SerializeField] bool log = true;

        public BallComponent Ball
        {
            get => ball;
            set => ball = value;
        }

        static readonly Fifini.Core.Settings.DebugOverlays[] OverlayCycle =
        {
            Fifini.Core.Settings.DebugOverlays.None,
            Fifini.Core.Settings.DebugOverlays.Trajectory | Fifini.Core.Settings.DebugOverlays.BallForces,
            Fifini.Core.Settings.DebugOverlays.Trajectory | Fifini.Core.Settings.DebugOverlays.SolverTrials,
            Fifini.Core.Settings.DebugOverlays.Trajectory | Fifini.Core.Settings.DebugOverlays.BallForces |
            Fifini.Core.Settings.DebugOverlays.SolverTrials | Fifini.Core.Settings.DebugOverlays.Colliders,
        };
        int _overlayIndex;

        void Reset() => ball = GetComponent<BallComponent>();

        void Awake()
        {
            if (ball == null) ball = GetComponent<BallComponent>();
        }

        void Update()
        {
            // Stage D: developer-only keys. Off in release builds (FiFini ▸ Debug ▸ Test Inputs in the editor,
            // -fifiniDebug in a build).
            if (!Fifini.Runtime.Diagnostics.DebugToggles.TestInputs) return;
            if (ball == null) return;
            if (Pressed(KeyId.Kick)) KickAtRandomTarget();
            if (Pressed(KeyId.Reset)) ball.ResetToStart();
            if (Pressed(KeyId.Overlay)) CycleOverlays();
        }

        public ShotSolution KickAtRandomTarget()
        {
            ball.ResetToStart();
            var target = PitchGeometry.GoalMouthPoint(Random.Range(0.05f, 0.95f), Random.Range(0.1f, 0.9f),
                                                      ball.Simulator.Params.Radius);
            var request = new ShotRequest
            {
                Start = ball.StartPosition.ToNumerics(),
                Target = target,
                Speed = Random.Range(speedRange.x, speedRange.y),
                SideSpin = Random.Range(-maxSideSpin, maxSideSpin),
                TopSpin = Random.Range(-maxTopSpin, maxTopSpin),
                PlaneNormal = -System.Numerics.Vector3.UnitZ,
            };
            var sol = ball.SolveAndKick(request);
            if (log)
                Debug.Log($"[FiFini] Test kick → target {target.ToUnity()} | speed {request.Speed:F1} m/s, side spin " +
                          $"{request.SideSpin:F0} rad/s, top spin {request.TopSpin:F0} rad/s | converged {sol.Converged}, " +
                          $"{sol.Iterations} iterations, miss {sol.MissDistance * 100f:F2} cm, flight {sol.FlightTime:F2} s", this);
            return sol;
        }

        void CycleOverlays()
        {
            var host = SimulationHost.Find();
            if (host == null || host.Settings == null) return;
            _overlayIndex = (_overlayIndex + 1) % OverlayCycle.Length;
            const Fifini.Core.Settings.DebugOverlays ballBits =
                Fifini.Core.Settings.DebugOverlays.Trajectory | Fifini.Core.Settings.DebugOverlays.BallForces |
                Fifini.Core.Settings.DebugOverlays.SolverTrials | Fifini.Core.Settings.DebugOverlays.Colliders;
            host.Settings.Overlays = (host.Settings.Overlays & ~ballBits) | OverlayCycle[_overlayIndex];
            if (log) Debug.Log($"[FiFini] Ball overlays: {OverlayCycle[_overlayIndex]}", this);
        }

        enum KeyId { Kick, Reset, Overlay }

        static bool Pressed(KeyId key)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            switch (key)
            {
                case KeyId.Kick: return kb.kKey.wasPressedThisFrame;
                case KeyId.Reset: return kb.rKey.wasPressedThisFrame;
                default: return kb.oKey.wasPressedThisFrame;
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            switch (key)
            {
                case KeyId.Kick: return Input.GetKeyDown(KeyCode.K);
                case KeyId.Reset: return Input.GetKeyDown(KeyCode.R);
                default: return Input.GetKeyDown(KeyCode.O);
            }
#else
            return false;
#endif
        }
    }
}
