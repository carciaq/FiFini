using System;
using Fifini.Core.Player;
using Fifini.Core.Time;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// Drives a humanoid character from the simulation clock. The Animator component itself is disabled (Unity's frame
    /// time never moves it); <see cref="AdvanceTo"/> updates it by the simulated time elapsed, root motion is handed to
    /// whoever controls the character (<see cref="RootMotionOverride"/>: the kick sequence follows its run-up path,
    /// the goalkeeper scales its dive) or applied as is, then the foot IK runs. Slow motion and pause therefore affect
    /// the player exactly like the ball.
    ///
    /// Cost: by default the character animates <b>once per rendered frame</b>, up to the clock's current time (idle,
    /// keeper, wall: purely visual). Only while <see cref="FixedStepAnimation"/> is on (the kicker's run-up and kick
    /// until foot contact, set by <see cref="KickSequence"/>) does it animate every fixed step (120 Hz), so the foot
    /// meets the ball at the exact step the ball is launched.
    ///
    /// The animation event <c>OnFootContact</c> (added to the kick clips by the editor tools) is forwarded as
    /// <see cref="FootContact"/>.
    ///
    /// If <see cref="DriveFromSimClock"/> is off (fallback), the Animator runs normally with
    /// <c>speed = SimSettings.TimeScale</c> (0 when paused) and IK runs in LateUpdate.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class PlayerCharacter : MonoBehaviour, ISimulated, IReplayable
    {
        [Tooltip("Update the Animator from the simulation clock (recommended). Off: Unity updates it, scaled by TimeScale.")]
        [SerializeField] bool driveFromSimClock = true;

        [Tooltip("Unique id for the replay recorder.")]
        [SerializeField] string replayId = "player";

        [SerializeField] PlayerFootIk footIk;

        /// <summary>Handles root motion; return true when handled (otherwise it is applied to the transform).</summary>
        public delegate bool RootMotionHandler(Vector3 deltaPosition, Quaternion deltaRotation, float dt);

        public Animator Animator { get; private set; }
        public PlayerFootIk FootIk => footIk;
        public bool DriveFromSimClock => driveFromSimClock;
        public string ReplayId => replayId;

        /// <summary>Controller that consumes root motion (kick sequence, goalkeeper). Null = apply it.</summary>
        public RootMotionHandler RootMotionOverride;

        /// <summary>Raised by the foot-contact animation event of the kick clips.</summary>
        public event Action FootContact;

        /// <summary>Raised after every animation update (dt in animation seconds), before the foot IK.</summary>
        public event Action<float> Animated;

        /// <summary>Raised after the foot IK of every update (bones are final for this step).</summary>
        public event Action AfterIk;

        /// <summary>
        /// Animate every fixed step (120 Hz) instead of once per rendered frame. Turn on only while an animation event
        /// must land on an exact simulation step (kick contact); per-frame animation is several times cheaper.
        /// </summary>
        public bool FixedStepAnimation { get; set; }

        /// <summary>Simulation time up to which the character has been animated.</summary>
        public float AnimationTime => _animTime;

        /// <summary>Current simulation time (0 without a host).</summary>
        public float SimTime => _host != null && _host.Clock != null ? _host.Clock.Time : _animTime;

        /// <summary>The shared settings (null without a host).</summary>
        public Fifini.Core.Settings.SimSettings Settings => _host != null ? _host.Settings : null;

        SimulationHost _host;
        bool _registered;
        float _animTime = float.NaN;
        float _stepDt;
        bool _rootHandledThisUpdate;
        bool _started;

        void Awake()
        {
            Animator = GetComponent<Animator>();
            Animator.applyRootMotion = true;
            Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (footIk == null) footIk = GetComponent<PlayerFootIk>();
        }

        void OnEnable() => TryRegister();

        void Start()
        {
            _started = true;
            // The Animator initialises while enabled; afterwards it is only moved by Animator.Update from the steps.
            if (driveFromSimClock) Animator.enabled = false;
            TryRegister();
        }

        void OnDisable()
        {
            if (_registered && _host != null) _host.Unregister(this, this);
            _registered = false;
        }

        void TryRegister()
        {
            if (_registered || !_started) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return;
            _host.Register(this, this);
            _registered = true;
            _animTime = _host.Clock.Time;
        }

        void Update()
        {
            if (!_registered) TryRegister();
            if (driveFromSimClock)
            {
                // Per-frame animation up to the clock's time (SimulationHost advanced it earlier this frame, order -1000).
                // A no-op when the fixed steps already animated up to now.
                if (_registered && _host != null && _host.Clock != null)
                    using (Fifini.Runtime.Diagnostics.FifiniProfiling.Measure(Fifini.Core.Diagnostics.SimSystem.Player))
                        AdvanceTo(_host.Clock.Time);
                return;
            }
            Animator.enabled = true;
            var s = Settings;
            Animator.speed = s == null ? 1f : (s.Paused ? 0f : Mathf.Max(0f, s.TimeScale));
        }

        void LateUpdate()
        {
            if (driveFromSimClock) return;
            AfterAnimation(Time.deltaTime * Animator.speed);
        }

        /// <summary>ISimulated: animate up to the end of this step, only while <see cref="FixedStepAnimation"/> is on.</summary>
        public void Step(float dt, float time)
        {
            if (FixedStepAnimation) AdvanceTo(time + dt);
        }

        /// <summary>
        /// Animates the character up to simulation time <paramref name="time"/>. Several callers may ask for the same
        /// time (the fixed step, then the per-frame update); only the first call animates.
        /// </summary>
        public void AdvanceTo(float time)
        {
            if (!driveFromSimClock || !isActiveAndEnabled) return;
            if (float.IsNaN(_animTime)) _animTime = time;
            float dt = time - _animTime;
            // The clock went back (reset, replay seek): continue from there instead of freezing until it catches up.
            if (dt < -0.25f) { _animTime = time; return; }
            if (dt <= 1e-6f) return;
            _animTime = time;
            _stepDt = dt;
            _rootHandledThisUpdate = false;
            Animator.Update(dt);
            if (!_rootHandledThisUpdate) HandleRootMotion(Animator.deltaPosition, Animator.deltaRotation, dt);
            AfterAnimation(dt);
        }

        void OnAnimatorMove()
        {
            if (Animator == null) return;
            float dt = driveFromSimClock ? _stepDt : Time.deltaTime * Animator.speed;
            HandleRootMotion(Animator.deltaPosition, Animator.deltaRotation, dt);
            _rootHandledThisUpdate = true;
        }

        void HandleRootMotion(Vector3 deltaPosition, Quaternion deltaRotation, float dt)
        {
            if (dt <= 0f) return;
            if (RootMotionOverride != null && RootMotionOverride(deltaPosition, deltaRotation, dt)) return;
            deltaPosition.y = 0f;
            transform.position += deltaPosition;
            transform.rotation = YawOnly(deltaRotation) * transform.rotation;
        }

        void AfterAnimation(float dt)
        {
            Animated?.Invoke(dt);
            if (footIk != null && footIk.isActiveAndEnabled) footIk.Apply();
            AfterIk?.Invoke();
        }

        /// <summary>Scene-build setup.</summary>
        public void Configure(PlayerFootIk ik, string id)
        {
            footIk = ik;
            if (!string.IsNullOrEmpty(id)) replayId = id;
        }

        /// <summary>Called by the animation event placed on the kick clips.</summary>
        public void OnFootContact() => FootContact?.Invoke();

        /// <summary>Jumps to a state immediately (no blending) and shows the pose right away.</summary>
        public void Play(string state, float normalizedTime = 0f)
        {
            if (!Application.isPlaying) return;
            if (Animator == null) Animator = GetComponent<Animator>();
            if (Animator.runtimeAnimatorController == null) return;
            Animator.speed = 1f;
            Animator.Play(state, 0, normalizedTime);
            _stepDt = 0f; // no root motion from the jump
            if (driveFromSimClock) Animator.Update(0f);
        }

        /// <summary>Places the character on the ground at <paramref name="position"/>, facing <paramref name="rotation"/>.</summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            position.y = 0f;
            transform.SetPositionAndRotation(position, YawOnly(rotation));
        }

        public void SetFloat(int id, float value) { if (Animator.runtimeAnimatorController != null) Animator.SetFloat(id, value); }
        public void SetBool(int id, bool value) { if (Animator.runtimeAnimatorController != null) Animator.SetBool(id, value); }
        public void SetInteger(int id, int value) { if (Animator.runtimeAnimatorController != null) Animator.SetInteger(id, value); }
        public void SetTrigger(int id) { if (Animator.runtimeAnimatorController != null) Animator.SetTrigger(id); }
        public void ResetTrigger(int id) { if (Animator.runtimeAnimatorController != null) Animator.ResetTrigger(id); }

        public static Quaternion YawOnly(Quaternion q)
        {
            Vector3 f = q * Vector3.forward;
            f.y = 0f;
            return f.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(f.normalized, Vector3.up) : Quaternion.identity;
        }

        // ---------- replay: root pose + animator state (ReplayAnimState: blend-safe index + normalized time) ----------

        public int StateSize => 5 + ReplayAnimState.Size;

        public void WriteState(Span<float> dst)
        {
            Vector3 p = transform.position;
            Vector3 f = transform.forward;
            dst[0] = p.x; dst[1] = p.y; dst[2] = p.z;
            dst[3] = f.x; dst[4] = f.z;
            int index = -1;
            float t = 0f;
            if (Animator != null && Animator.runtimeAnimatorController != null)
            {
                var info = Animator.IsInTransition(0) ? Animator.GetNextAnimatorStateInfo(0) : Animator.GetCurrentAnimatorStateInfo(0);
                for (int i = 0; i < PlayerAnimatorIds.States.Length; i++)
                    if (info.IsName(PlayerAnimatorIds.States[i])) { index = i; break; }
                t = info.normalizedTime;
            }
            ReplayAnimState.Encode(index, t, dst.Slice(5));
        }

        public void ReadState(ReadOnlySpan<float> src)
        {
            var f = new Vector3(src[3], 0f, src[4]);
            transform.SetPositionAndRotation(new Vector3(src[0], src[1], src[2]),
                                             f.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(f.normalized) : transform.rotation);
            // A frame blended across a state change keeps the current pose (no snap to an unrelated state or time).
            if (!ReplayAnimState.TryDecode(src.Slice(5), out int index, out float time)) return;
            if (index < 0 || index >= PlayerAnimatorIds.States.Length || Animator == null) return;
            if (Animator.runtimeAnimatorController == null) return;
            Animator.Play(PlayerAnimatorIds.States[index], 0, time);
            _stepDt = 0f;
            Animator.Update(0f);
            if (footIk != null) footIk.ClearGoals();
        }
    }
}
