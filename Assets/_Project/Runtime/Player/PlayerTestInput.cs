using Fifini.Core.Ball;
using Fifini.Core.SetPieces;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// TEMPORARY test harness for the player (until C2's set-piece director drives the kicker and keeper):
    /// <b>F5</b> penalty, <b>F6</b> curled free kick, <b>F7</b> side-foot pass, <b>F8</b> shirt: our cloth → Unity Cloth →
    /// skinned. Each kick puts the ball on its spot, places the kicker at the start of the planned run-up and plays
    /// the run-up; at foot contact the ball gets the solver's velocity and spin, and the goalkeeper reacts to where
    /// the solved trajectory crosses the goal line.
    /// </summary>
    public sealed class PlayerTestInput : MonoBehaviour
    {
        [SerializeField] KickSequence kicker;
        [SerializeField] GoalkeeperController keeper;
        [SerializeField] BallComponent ball;
        [Tooltip("Free-kick spot (ball centre on the ground).")]
        [SerializeField] Vector3 freeKickSpot = new Vector3(-7f, 0f, 21f);
        [Tooltip("Goalkeeper reaction delay after contact, s.")]
        [SerializeField] float keeperReaction = 0.25f;
        [SerializeField] bool log = true;

        public void Configure(KickSequence k, GoalkeeperController g, BallComponent b)
        {
            kicker = k;
            keeper = g;
            ball = b;
        }

        void Update()
        {
            // Stage D: developer-only keys. Off in release builds (FiFini ▸ Debug ▸ Test Inputs in the editor,
            // -fifiniDebug in a build).
            if (!Fifini.Runtime.Diagnostics.DebugToggles.TestInputs) return;
            if (kicker == null || ball == null) return;
            if (Pressed(0)) Penalty();
            if (Pressed(1)) FreeKick();
            if (Pressed(2)) Pass();
            if (Pressed(3))
            {
                var mode = PlayerShirt.CycleAll();
                if (log) Debug.Log($"[FiFini] Shirt: {mode}", this);
            }
        }

        public void Penalty()
        {
            float u = Random.value < 0.5f ? Random.Range(0.08f, 0.25f) : Random.Range(0.75f, 0.92f);
            Shoot(PitchGeometry.PenaltySpot.ToUnity(), PitchGeometry.GoalMouthPoint(u, Random.Range(0.2f, 0.8f)).ToUnity(),
                  25f, 0f, KickStyle.Penalty);
        }

        public void FreeKick()
        {
            // Right-footer from the left of the goal, curling (inside of the foot) into the far top corner.
            Shoot(freeKickSpot, PitchGeometry.GoalMouthPoint(0.88f, 0.82f).ToUnity(), 26f, -35f, KickStyle.InstepStrike);
        }

        public void Pass()
        {
            Vector3 spot = new Vector3(4f, 0f, 20f);
            Shoot(spot, new Vector3(-6f, 0.11f, 12f), 12f, 0f, KickStyle.SidePass);
        }

        void Shoot(Vector3 spot, Vector3 target, float speed, float sideSpin, KickStyle style)
        {
            float r = ball.Simulator.Params.Radius;
            spot.y = r;
            ball.Place(spot);
            var request = new ShotRequest
            {
                Start = spot.ToNumerics(),
                Target = target.ToNumerics(),
                Speed = speed,
                SideSpin = sideSpin,
                PlaneNormal = target.z < 0.5f ? -System.Numerics.Vector3.UnitZ : System.Numerics.Vector3.Zero,
            };
            if (keeper != null)
                keeper.Idle(new Vector3(0f, 0f, 0.3f), Quaternion.LookRotation(Vector3.forward));
            kicker.PlaceForShot(spot, target, sideSpin, style);
            kicker.PlayShot(request, style, OnKicked);
            if (log) Debug.Log($"[FiFini] Test {style}: ball {spot}, target {target}, {speed:F0} m/s, spin {sideSpin:F0} rad/s", this);
        }

        void OnKicked(ShotSolution solution)
        {
            if (log)
                Debug.Log($"[FiFini] Ball launched: v = {solution.Velocity.ToUnity()} m/s, ω = {solution.AngularVelocity.ToUnity()} " +
                          $"rad/s, miss {solution.MissDistance * 100f:F1} cm, flight {solution.FlightTime:F2} s", this);
            if (keeper == null) return;
            var host = SimulationHost.Instance;
            float now = host != null && host.Clock != null ? host.Clock.Time : 0f;
            // Where the shot crosses the goal line: last solver trial path point (the converged one).
            Vector3 intercept = ball.Simulator.State.Position.ToUnity();
            var paths = solution.TrialPaths;
            if (paths != null && paths.Count > 0 && paths[paths.Count - 1].Count > 0)
            {
                var last = paths[paths.Count - 1];
                intercept = last[last.Count - 1].ToUnity();
            }
            if (intercept.z > 2f) return; // not a shot at goal
            keeper.React(intercept, now + keeperReaction, now + Mathf.Max(keeperReaction + 0.1f, solution.FlightTime));
        }

        static bool Pressed(int key)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            switch (key)
            {
                case 0: return kb.f5Key.wasPressedThisFrame;
                case 1: return kb.f6Key.wasPressedThisFrame;
                case 2: return kb.f7Key.wasPressedThisFrame;
                default: return kb.f8Key.wasPressedThisFrame;
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            switch (key)
            {
                case 0: return Input.GetKeyDown(KeyCode.F5);
                case 1: return Input.GetKeyDown(KeyCode.F6);
                case 2: return Input.GetKeyDown(KeyCode.F7);
                default: return Input.GetKeyDown(KeyCode.F8);
            }
#else
            return false;
#endif
        }
    }
}
