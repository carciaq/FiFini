using Fifini.Core.Player;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// The player's shirt is a plain skinned mesh following the bones (no cloth simulation). Its motion is a cheap
    /// vertex-shader ripple (<c>Fifini/Shirt</c>, Rendering/Player/FifiniShirt.shader) driven by the shared wind
    /// (<c>FifiniWind</c>) and the player's ground speed, weighted by the mask in the shirt mesh's UV2.x (0 at the
    /// collar, 1 at the hem and cuffs). This component measures the speed once per rendered frame on simulated time
    /// (<see cref="ShirtMotion"/>) and hands it to the shirt renderer through a MaterialPropertyBlock.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerShirt : MonoBehaviour
    {
        public static readonly int SpeedId = Shader.PropertyToID("_ShirtSpeed");
        public static readonly int RippleScaleId = Shader.PropertyToID("_ShirtRippleScale");

        /// <summary>Global switch for the ripple (1 = on). Kept for the old developer test key.</summary>
        public static bool RippleEnabled = true;

        [SerializeField] Renderer shirtRenderer;
        [Tooltip("Smoothing time of the speed fed to the shader, s.")]
        [SerializeField] float smoothingTime = 0.2f;

        readonly ShirtMotion _motion = new ShirtMotion();
        MaterialPropertyBlock _block;
        float _sentSpeed = -1f, _sentScale = -1f;

        public Renderer ShirtRenderer => shirtRenderer;
        public float Speed => _motion.Speed;

        /// <summary>Scene-build setup.</summary>
        public void Configure(Renderer shirt) => shirtRenderer = shirt;

        void OnEnable()
        {
            _motion.Reset();
            _sentSpeed = _sentScale = -1f;
        }

        void LateUpdate()
        {
            if (shirtRenderer == null) return;
            var host = SimulationHost.Instance;
            float time = host != null && host.Clock != null ? host.Clock.Time : Time.time;
            _motion.SmoothingTime = smoothingTime;
            float speed = _motion.Update(transform.position.ToNumerics(), time);
            float scale = RippleEnabled ? 1f : 0f;
            // Only touch the renderer when the value visibly changes.
            if (Mathf.Abs(speed - _sentSpeed) < 0.02f && scale == _sentScale) return;
            _block ??= new MaterialPropertyBlock();
            shirtRenderer.GetPropertyBlock(_block);
            _block.SetFloat(SpeedId, speed);
            _block.SetFloat(RippleScaleId, scale);
            shirtRenderer.SetPropertyBlock(_block);
            _sentSpeed = speed;
            _sentScale = scale;
        }

        /// <summary>
        /// Toggles the shirt ripple on every player. Only used by the developer test key (PlayerTestInput, removed by
        /// the demo cleanup); delete together with it.
        /// </summary>
        public static string CycleAll()
        {
            RippleEnabled = !RippleEnabled;
            return RippleEnabled ? "skinned + ripple" : "skinned (no ripple)";
        }
    }
}
