using Fifini.Core.SetPieces;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Game.Feel
{
    /// <summary>
    /// G3b: faint additive trail behind the ball during a shot. A <see cref="TrailRenderer"/> on its own object (not a
    /// child of the ball, whose transform is scaled to the ball radius) follows the rendered ball every LateUpdate, after
    /// <see cref="BallComponent"/> has interpolated it. It emits from <see cref="GameFeelHub.Launched"/> until the shot is
    /// decided, and is cleared instantly on <see cref="GameFeelHub.BallReset"/> — while it does not emit, moving the ball
    /// back to its spot draws nothing, so no streak crosses the pitch.
    /// </summary>
    [DefaultExecutionOrder(1000)]   // after BallComponent.LateUpdate placed the ball
    [RequireComponent(typeof(TrailRenderer))]
    [DisallowMultipleComponent]
    public sealed class BallTrail : MonoBehaviour
    {
        public const string ShaderName = "Fifini/BallTrail";

        [SerializeField] GameFeelHub hub;
        [Tooltip("Real seconds a trail point lives.")]
        [SerializeField] float lifetime = 0.35f;
        [Tooltip("Width at the ball, as a fraction of the ball diameter (tapers to 0 at the end).")]
        [SerializeField] float widthOfDiameter = 0.85f;
        [SerializeField] Color color = new Color(1f, 0.97f, 0.9f, 0.35f);
        [Tooltip("Keep emitting this many real seconds after the shot is decided (the ball still flies into the net).")]
        [SerializeField] float tailAfterDecision = 0.15f;

        TrailRenderer _trail;
        bool _hooked;
        GameFeelHub _hookedHub;
        float _stopAt = -1f;
        bool _clearPending;
        bool _widthFromBall;

        public GameFeelHub Hub { get => hub; set => hub = value; }

        void Awake()
        {
            _trail = GetComponent<TrailRenderer>();
            Configure(_trail, 0.22f);
            _trail.emitting = false;
            EnsureMaterial();
        }

        /// <summary>Trail settings (also used by the scene build step).</summary>
        public void Configure(TrailRenderer trail, float ballDiameter)
        {
            if (trail == null) return;
            trail.time = Mathf.Max(0.05f, lifetime);
            trail.widthMultiplier = Mathf.Max(0.01f, ballDiameter * widthOfDiameter);
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(color.a * 0.4f, 0.4f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = gradient;
            trail.minVertexDistance = 0.08f;
            trail.numCapVertices = 2;
            trail.numCornerVertices = 0;
            trail.alignment = LineAlignment.View;
            trail.textureMode = LineTextureMode.Stretch;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.generateLightingData = false;
            trail.autodestruct = false;
        }

        void EnsureMaterial()
        {
            if (_trail.sharedMaterial != null) return;
            var shader = Shader.Find(ShaderName);
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
            {
                Debug.LogWarning("[FiFini] BallTrail: no trail shader found; the trail is off.", this);
                enabled = false;
                return;
            }
            _trail.sharedMaterial = new Material(shader) { name = "BallTrail (runtime)" };
        }

        void OnEnable() => Hook(true);

        void OnDisable()
        {
            Hook(false);
            if (_trail != null)
            {
                _trail.emitting = false;
                _trail.Clear();
            }
        }

        void Hook(bool on)
        {
            if (_hooked && _hookedHub != null)
            {
                _hookedHub.Launched -= OnLaunched;
                _hookedHub.ShotDecided -= OnDecided;
                _hookedHub.BallReset -= OnReset;
            }
            _hooked = false;
            _hookedHub = null;
            if (!on) return;
            if (hub == null) hub = GameFeelHub.Instance;
            if (hub == null) return;
            hub.Launched += OnLaunched;
            hub.ShotDecided += OnDecided;
            hub.BallReset += OnReset;
            _hookedHub = hub;
            _hooked = true;
        }

        void OnLaunched()
        {
            _stopAt = -1f;
            _clearPending = true;   // start clean at the kick spot
            if (_trail != null) _trail.emitting = true;
        }

        void OnDecided(ShotOutcome outcome)
        {
            _stopAt = Time.unscaledTime + Mathf.Max(0f, tailAfterDecision);
        }

        void OnReset()
        {
            _stopAt = -1f;
            _clearPending = true;
            if (_trail != null) _trail.emitting = false;
        }

        void LateUpdate()
        {
            if (!_hooked || _hookedHub == null)
            {
                Hook(true);
                if (!_hooked) return;
            }
            var ball = hub.Ball;
            if (ball == null) return;
            if (!_widthFromBall && ball.Simulator != null && ball.Simulator.Params != null)
            {
                _widthFromBall = true;
                _trail.widthMultiplier = Mathf.Max(0.01f, 2f * ball.Simulator.Params.Radius * widthOfDiameter);
            }

            if (_stopAt >= 0f && Time.unscaledTime >= _stopAt)
            {
                _stopAt = -1f;
                _trail.emitting = false;
            }

            transform.position = ball.transform.position;
            if (_clearPending)
            {
                _clearPending = false;
                _trail.Clear();
            }
        }
    }
}
