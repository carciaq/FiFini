using Fifini.Core.Ball;
using Fifini.Core.Settings;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime
{
    /// <summary>
    /// Owns the <see cref="BallSimulator"/>, registers it with the <see cref="SimulationHost"/> clock (and the replay
    /// list), keeps its <c>Params</c>/<c>Environment</c> pointing at <see cref="SimSettings"/> every frame, and renders
    /// position + orientation interpolated between the last two fixed steps with <c>SimClock.Alpha</c>.
    ///
    /// The GameObject's mesh is a unit-radius ball (see Editor ▸ FiFini ▸ Ball ▸ Generate Ball Mesh); the transform
    /// scale is set to the physical radius.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BallComponent : MonoBehaviour
    {
        [Tooltip("Ball centre when the scene starts and after ResetToStart (default: on the penalty spot).")]
        [SerializeField] Vector3 startPosition = new Vector3(0f, 0.11f, 11f);

        [Tooltip("Collide with the goal frame (posts + crossbar from PitchGeometry).")]
        [SerializeField] bool addGoalFrame = true;

        [Tooltip("Radius of the mesh in its own units (the generated mesh is a unit sphere).")]
        [SerializeField] float meshRadius = 1f;

        SimulationHost _host;
        bool _registered;

        public BallSimulator Simulator { get; private set; }
        public GoalFrame GoalFrame { get; private set; }

        /// <summary>Solver used by <see cref="SolveAndKick"/>; its time step follows the host clock.</summary>
        public ShootingShotSolver Solver { get; } = new ShootingShotSolver();

        /// <summary>Result of the last <see cref="SolveAndKick"/> (null before the first one).</summary>
        public ShotSolution LastSolution { get; private set; }

        public Vector3 StartPosition
        {
            get => startPosition;
            set => startPosition = value;
        }

        public bool AddGoalFrame
        {
            get => addGoalFrame;
            set => addGoalFrame = value;
        }

        /// <summary>Simulated time of the host clock (0 without a host).</summary>
        public float SimTime => _host != null && _host.Clock != null ? _host.Clock.Time : 0f;

        void Awake()
        {
            Simulator = new BallSimulator(new BallParams(), null);
            Simulator.Place(startPosition.ToNumerics());
            GoalFrame = GoalFrame.Create();
            if (addGoalFrame) GoalFrame.AddTo(Simulator);
        }

        void OnEnable() => TryRegister();

        void OnDisable()
        {
            if (_registered && _host != null) _host.Unregister(Simulator, Simulator);
            _registered = false;
        }

        void TryRegister()
        {
            if (_registered) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return; // host not awake yet: retry in Update
            SyncSettings();
            _host.Register(Simulator, Simulator);
            _registered = true;
        }

        void Update()
        {
            if (!_registered) TryRegister();
            SyncSettings();
        }

        /// <summary>Points the simulator at the shared settings (no copies, so UI edits apply on the next step).</summary>
        void SyncSettings()
        {
            if (_host == null || _host.Settings == null) return;
            var s = _host.Settings;
            if (!ReferenceEquals(Simulator.Params, s.Ball)) Simulator.Params = s.Ball;
            if (!ReferenceEquals(Simulator.Environment, s.Physics)) Simulator.Environment = s.Physics;
            if (_host.Clock != null) Solver.TimeStep = _host.Clock.FixedDt;
            if (addGoalFrame) GoalFrame.AddTo(Simulator);
            else GoalFrame.RemoveFrom(Simulator);
        }

        void LateUpdate()
        {
            float alpha = _host != null && _host.Clock != null ? Mathf.Clamp01(_host.Clock.Alpha) : 1f;
            var prev = Simulator.PreviousState;
            var cur = Simulator.State;
            transform.SetPositionAndRotation(
                Vector3.Lerp(prev.Position.ToUnity(), cur.Position.ToUnity(), alpha),
                Quaternion.Slerp(prev.Orientation.ToUnity(), cur.Orientation.ToUnity(), alpha));
            float scale = Simulator.Params.Radius / Mathf.Max(1e-4f, meshRadius);
            transform.localScale = new Vector3(scale, scale, scale);
        }

        // ---------- control ----------

        /// <summary>Teleports the ball (at rest).</summary>
        public void Place(Vector3 position) => Simulator.Place(position.ToNumerics());

        public void ResetToStart() => Place(startPosition);

        public void Kick(Vector3 velocity, Vector3 angularVelocity) =>
            Simulator.Kick(velocity.ToNumerics(), angularVelocity.ToNumerics());

        /// <summary>
        /// Solves for the launch velocity that reaches <c>request.Target</c> under the current settings (drag,
        /// Magnus, wind) and kicks. Leave <c>Start</c> at zero to kick from where the ball is; <c>StartTime</c> is
        /// set to the clock time of the next step.
        /// </summary>
        public ShotSolution SolveAndKick(ShotRequest request)
        {
            SyncSettings();
            if (request.Start == NVector3.Zero) request.Start = Simulator.State.Position;
            request.StartTime = SimTime;
            if (Simulator.State.Position != request.Start) Simulator.Place(request.Start);
            var solution = Solver.Solve(request, Simulator.Params, Simulator.Environment);
            LastSolution = solution;
            Simulator.Kick(solution.Velocity, solution.AngularVelocity);
            return solution;
        }
    }
}
