using Fifini.Core.Game;
using Fifini.Core.Settings;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.Runtime.Game.Feel
{
    /// <summary>
    /// G3b: the goal moment. When the whole ball crosses the line inside the goal (<see cref="GameFeelHub.GoalScored"/>):
    /// <list type="bullet">
    /// <item>brief slow motion through <c>SimSettings.TimeScale</c> (never <c>Time.timeScale</c>): ease to
    /// <see cref="slowMotionScale"/>, hold, ease back — in real (unscaled) time. The previous scale is always restored:
    /// at the end, on pause, on reset / a phase change other than Result, when disabled. Skipped while the benchmark runs;
    /// if anything else changes <c>TimeScale</c> meanwhile, the slow motion stops and leaves that value alone.</item>
    /// <item>a flash: a global URP <see cref="Volume"/> (created here, high priority) whose weight pulses 0 → 1 → 0. Its
    /// profile brightens (post exposure, saturation) and adds a warm vignette. The volume is disabled at weight 0.</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GoalMoment : MonoBehaviour
    {
        [SerializeField] GameFeelHub hub;

        [Header("Slow motion")]
        [SerializeField] bool slowMotion = true;
        [Range(0.05f, 1f)] [SerializeField] float slowMotionScale = 0.35f;
        [Tooltip("Real seconds to ease into slow motion.")]
        [SerializeField] float easeIn = 0.08f;
        [Tooltip("Real seconds at the slow-motion scale.")]
        [SerializeField] float hold = 0.5f;
        [Tooltip("Real seconds to ease back to real time.")]
        [SerializeField] float easeOut = 0.3f;

        [Header("Flash")]
        [SerializeField] bool flash = true;
        [Range(0f, 1f)] [SerializeField] float flashStrength = 1f;
        [SerializeField] float flashAttack = 0.04f;
        [SerializeField] float flashHold = 0.06f;
        [SerializeField] float flashRelease = 0.55f;
        [Tooltip("Post exposure (EV) at full flash.")]
        [SerializeField] float flashExposure = 0.8f;
        [SerializeField] float flashSaturation = 20f;
        [Range(0f, 1f)] [SerializeField] float flashVignette = 0.3f;
        [SerializeField] Color flashVignetteColor = new Color(1f, 0.85f, 0.45f);
        [SerializeField] float volumePriority = 100f;

        readonly GameFeelEnvelope _slow = new GameFeelEnvelope(0.08f, 0.5f, 0.3f);
        readonly GameFeelEnvelope _flash = new GameFeelEnvelope(0.04f, 0.06f, 0.55f);

        bool _slowActive;
        float _restoreScale = 1f;
        float _written = float.NaN;
        Volume _volume;
        VolumeProfile _profile;
        GameFeelHub _hookedHub;

        public GameFeelHub Hub { get => hub; set => hub = value; }

        /// <summary>True while this component owns <c>SimSettings.TimeScale</c>.</summary>
        public bool SlowMotionActive => _slowActive;

        /// <summary>Current weight of the flash volume (0..1).</summary>
        public float FlashWeight => _volume != null ? _volume.weight : 0f;

        void Awake() => CreateVolume();

        void CreateVolume()
        {
            if (_volume != null) return;
            _profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _profile.name = "Goal Flash (runtime)";
            var color = _profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(flashExposure);
            color.saturation.Override(flashSaturation);
            var vignette = _profile.Add<Vignette>(true);
            vignette.intensity.Override(flashVignette);
            vignette.smoothness.Override(0.6f);
            vignette.color.Override(flashVignetteColor);

            _volume = gameObject.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = volumePriority;
            _volume.weight = 0f;
            _volume.sharedProfile = _profile;
            _volume.enabled = false;
        }

        void OnEnable() => Hook();

        void OnDisable()
        {
            Unhook();
            EndSlowMotion();
            StopFlash();
        }

        void OnDestroy()
        {
            if (_profile != null) Destroy(_profile);
        }

        void Hook()
        {
            Unhook();
            if (hub == null) hub = GameFeelHub.Instance;
            if (hub == null) return;
            hub.GoalScored += OnGoal;
            hub.BallReset += OnReset;
            hub.PhaseChanged += OnPhaseChanged;
            _hookedHub = hub;
        }

        void Unhook()
        {
            if (_hookedHub == null) return;
            _hookedHub.GoalScored -= OnGoal;
            _hookedHub.BallReset -= OnReset;
            _hookedHub.PhaseChanged -= OnPhaseChanged;
            _hookedHub = null;
        }

        // ======================================================================================================
        // Events

        void OnGoal()
        {
            if (hub == null || hub.BenchmarkRunning) return;   // the benchmark measures the plain game
            if (flash && flashStrength > 0f)
            {
                _flash.Attack = flashAttack;
                _flash.Hold = flashHold;
                _flash.Release = flashRelease;
                _flash.Start();
            }
            if (!slowMotion || hub.Paused) return;
            var settings = hub.Settings;
            if (settings == null) return;
            if (!_slowActive)
            {
                float current = settings.TimeScale;
                _restoreScale = float.IsFinite(current) && current > 0f ? current : 1f;
            }
            _slow.Attack = easeIn;
            _slow.Hold = hold;
            _slow.Release = easeOut;
            _slow.Start();
            _slowActive = true;
            Write(settings, _restoreScale);
        }

        void OnReset() => EndSlowMotion();

        void OnPhaseChanged(GamePhase from, GamePhase to)
        {
            // The goal moves the game to Result in the same frame; anything else ends the moment.
            if (to != GamePhase.Result && to != GamePhase.Flight) EndSlowMotion();
        }

        // ======================================================================================================
        // Frame update (real time)

        void Update()
        {
            if (_hookedHub == null)
            {
                Hook();
                if (_hookedHub == null) return;
            }
            float dt = Time.unscaledDeltaTime;
            if (_slowActive) UpdateSlowMotion(dt);
            UpdateFlash(dt);
        }

        void UpdateSlowMotion(float dt)
        {
            var settings = hub != null ? hub.Settings : null;
            if (settings == null)
            {
                _slowActive = false;
                _slow.Stop();
                return;
            }
            // Someone else took over the time scale (benchmark, debug tool): stop without touching it.
            if (hub.BenchmarkRunning || (!float.IsNaN(_written) && settings.TimeScale != _written))
            {
                _slowActive = false;
                _slow.Stop();
                _written = float.NaN;
                return;
            }
            if (hub.Paused)
            {
                EndSlowMotion();
                return;
            }
            float v = _slow.Advance(dt);
            if (!_slow.Active)
            {
                EndSlowMotion();
                return;
            }
            float target = _restoreScale * Mathf.Clamp(slowMotionScale, 0.05f, 1f);
            Write(settings, Mathf.Lerp(_restoreScale, target, v));
        }

        void Write(SimSettings settings, float scale)
        {
            settings.TimeScale = scale;
            _written = scale;
        }

        /// <summary>Back to the time scale from before the goal (if this component still owns it).</summary>
        void EndSlowMotion()
        {
            if (_slowActive && hub != null)
            {
                var settings = hub.Settings;
                if (settings != null && (float.IsNaN(_written) || settings.TimeScale == _written))
                    settings.TimeScale = _restoreScale;
            }
            _slowActive = false;
            _slow.Stop();
            _written = float.NaN;
        }

        void UpdateFlash(float dt)
        {
            if (_volume == null) return;
            if (!_flash.Active)
            {
                if (_volume.enabled) StopFlash();
                return;
            }
            float w = _flash.Advance(dt) * Mathf.Clamp01(flashStrength);
            if (!_volume.enabled) _volume.enabled = true;
            _volume.weight = w;
        }

        void StopFlash()
        {
            _flash.Stop();
            if (_volume == null) return;
            _volume.weight = 0f;
            _volume.enabled = false;
        }
    }
}
