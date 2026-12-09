using System.Collections.Generic;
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
    /// Also draws the ball debug overlays selected in <see cref="SimSettings.Overlays"/>.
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

        [Header("Debug overlays")]
        [SerializeField] int trailCapacity = 1200;
        [Tooltip("Metres of arrow per newton.")]
        [SerializeField] float forceArrowScale = 0.3f;
        [Tooltip("Metres of arrow per m/s.")]
        [SerializeField] float velocityArrowScale = 0.06f;
        [SerializeField] float predictionSeconds = 3f;

        static readonly Color TrailColor = new Color(1f, 0.85f, 0.1f);
        static readonly Color PredictionColor = new Color(0.3f, 0.9f, 1f, 0.8f);
        static readonly Color GravityColor = new Color(0.35f, 0.55f, 1f);
        static readonly Color DragColor = new Color(1f, 0.3f, 0.25f);
        static readonly Color MagnusColor = new Color(1f, 0.3f, 1f);
        static readonly Color TotalColor = Color.white;
        static readonly Color VelocityColor = new Color(0.3f, 1f, 0.35f);
        static readonly Color SpinColor = new Color(1f, 0.6f, 0.1f);
        static readonly Color TrialColor = new Color(0.65f, 0.65f, 0.65f, 0.6f);
        static readonly Color FinalTrialColor = new Color(0.2f, 1f, 0.4f);
        static readonly Color ColliderColor = new Color(0.2f, 1f, 1f);

        SimulationHost _host;
        bool _registered;
        readonly List<Vector3> _trail = new List<Vector3>();
        readonly List<Vector3> _scratch = new List<Vector3>();
        ShotRequest _lastRequest;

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
            Simulator.Kicked += _ => _trail.Clear();
            GoalFrame = GoalFrame.Create();
            if (addGoalFrame) GoalFrame.AddTo(Simulator);
        }

        void OnEnable() => TryRegister();

        void OnDisable()
        {
            if (_registered && _host != null)
            {
                _host.Unregister(Simulator, Simulator);
                _host.Advanced -= OnAdvanced;
            }
            _registered = false;
        }

        void TryRegister()
        {
            if (_registered) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return; // host not awake yet: retry in Update
            SyncSettings();
            _host.Register(Simulator, Simulator);
            _host.Advanced += OnAdvanced;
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

        void OnAdvanced(int steps)
        {
            if (steps <= 0) return;
            var p = Simulator.State.Position.ToUnity();
            if (_trail.Count > 0 && (p - _trail[_trail.Count - 1]).sqrMagnitude < 1e-6f) return;
            if (_trail.Count >= trailCapacity) _trail.RemoveAt(0);
            _trail.Add(p);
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

            if (_host != null && _host.Settings != null && _host.Settings.Overlays != DebugOverlays.None)
                DrawOverlays(_host.Settings);
        }

        // ---------- control ----------

        /// <summary>Teleports the ball (at rest) and clears the trail.</summary>
        public void Place(Vector3 position)
        {
            Simulator.Place(position.ToNumerics());
            _trail.Clear();
        }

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
            _lastRequest = request;
            Simulator.Kick(solution.Velocity, solution.AngularVelocity);
            return solution;
        }

        // ---------- overlays ----------

        void DrawOverlays(SimSettings settings)
        {
            var state = Simulator.State;
            Vector3 pos = transform.position;

            if (settings.Has(DebugOverlays.Trajectory))
            {
                if (_trail.Count > 1) DebugLines.Polyline(_trail, TrailColor);
                if (!Simulator.OnGround && state.Velocity.LengthSquared() > 0.25f)
                {
                    var path = BallSimulator.Predict(state, Simulator.Params, Simulator.Environment, SimTime,
                                                     predictionSeconds, Solver.TimeStep, Simulator.GroundHeight);
                    _scratch.Clear();
                    for (int i = 0; i < path.Count; i += 2) _scratch.Add(path[i].ToUnity());
                    DebugLines.Polyline(_scratch, PredictionColor);
                }
            }

            if (settings.Has(DebugOverlays.BallForces))
            {
                var f = Simulator.LastForces;
                DebugLines.Arrow(pos, f.Gravity.ToUnity() * forceArrowScale, GravityColor);
                DebugLines.Arrow(pos, f.Drag.ToUnity() * forceArrowScale, DragColor);
                DebugLines.Arrow(pos, f.Magnus.ToUnity() * forceArrowScale, MagnusColor);
                DebugLines.Arrow(pos, f.Total.ToUnity() * forceArrowScale, TotalColor, 0.05f);
                DebugLines.Arrow(pos, state.Velocity.ToUnity() * velocityArrowScale, VelocityColor);
                Vector3 w = state.AngularVelocity.ToUnity();
                if (w.sqrMagnitude > 1f)
                {
                    // spin axis through the ball, length ∝ rate (0.01 m per rad/s)
                    Vector3 axis = w * 0.01f;
                    DebugLines.Line(pos - axis, pos + axis, SpinColor);
                }
            }

            if (settings.Has(DebugOverlays.SolverTrials) && LastSolution != null)
            {
                var trials = LastSolution.TrialPaths;
                for (int t = 0; t < trials.Count; t++)
                {
                    _scratch.Clear();
                    foreach (var q in trials[t]) _scratch.Add(q.ToUnity());
                    DebugLines.Polyline(_scratch, t == trials.Count - 1 ? FinalTrialColor : TrialColor);
                }
                Vector3 target = _lastRequest.Target.ToUnity();
                const float s = 0.15f;
                Color c = LastSolution.Converged ? FinalTrialColor : DragColor;
                DebugLines.Line(target - Vector3.right * s, target + Vector3.right * s, c);
                DebugLines.Line(target - Vector3.up * s, target + Vector3.up * s, c);
                DebugLines.Circle(target, Vector3.forward, Simulator.Params.Radius, c);
            }

            if (settings.Has(DebugOverlays.Colliders))
            {
                foreach (var o in Simulator.Obstacles)
                    if (o is Fifini.Core.Physics.CapsuleShape cap) DrawCapsule(cap);
                DebugLines.Circle(pos, Vector3.up, Simulator.Params.Radius, ColliderColor);
                DebugLines.Circle(pos, Vector3.right, Simulator.Params.Radius, ColliderColor);
            }
        }

        static void DrawCapsule(Fifini.Core.Physics.CapsuleShape cap)
        {
            Vector3 a = cap.A.ToUnity(), b = cap.B.ToUnity();
            Vector3 axis = b - a;
            if (axis.sqrMagnitude < 1e-8f) return;
            Vector3 dir = axis.normalized;
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.95f ? Vector3.up : Vector3.right).normalized * cap.Radius;
            Vector3 side2 = Vector3.Cross(dir, side);
            DebugLines.Line(a + side, b + side, ColliderColor);
            DebugLines.Line(a - side, b - side, ColliderColor);
            DebugLines.Line(a + side2, b + side2, ColliderColor);
            DebugLines.Line(a - side2, b - side2, ColliderColor);
            DebugLines.Circle(a, dir, cap.Radius, ColliderColor, 12);
            DebugLines.Circle(b, dir, cap.Radius, ColliderColor, 12);
        }
    }
}
