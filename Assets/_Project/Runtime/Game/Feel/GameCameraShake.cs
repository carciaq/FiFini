using Fifini.Core.Game;
using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEngine;

namespace Fifini.Runtime.Game.Feel
{
    /// <summary>
    /// G3b: camera shake through Cinemachine 3 impulses. A strong, short bump when the ball hits a post or the crossbar
    /// (<see cref="GameFeelHub.FrameHit"/>) and a light one on the kick (<see cref="GameFeelHub.Kicked"/>), both scaled
    /// with the impact speed. The <see cref="CinemachineImpulseSource"/>s are uniform (no distance falloff); every game
    /// camera of the <see cref="CameraRig"/> needs a <see cref="CinemachineImpulseListener"/> — the scene step adds them,
    /// and <see cref="EnsureListeners"/> adds missing ones at runtime too. The listener only offsets the camera state
    /// after its pipeline, so it never fights <c>GameCameraDirector</c>, which places the camera transforms.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameCameraShake : MonoBehaviour
    {
        /// <summary>Impulse channel used by the game's shakes (Cinemachine's default channel 1).</summary>
        public const int Channel = 1;

        static readonly string[] CameraNames = { CameraRig.Overview, CameraRig.Aim, CameraRig.Flight, CameraRig.Goal };

        [SerializeField] GameFeelHub hub;
        [SerializeField] CinemachineImpulseSource frameImpulse;
        [SerializeField] CinemachineImpulseSource kickImpulse;

        [Header("Goal frame (post / crossbar)")]
        [Tooltip("Impulse strength (≈ metres of camera offset) of a full-speed frame hit.")]
        [SerializeField] float frameForce = 0.22f;
        [SerializeField] float frameMinSpeed = 2f;
        [SerializeField] float frameFullSpeed = 25f;

        [Header("Kick")]
        [SerializeField] float kickForce = 0.05f;
        [SerializeField] float kickMinSpeed = 6f;
        [SerializeField] float kickFullSpeed = 32f;

        [Header("Listeners")]
        [Tooltip("Add a CinemachineImpulseListener to the rig's cameras at runtime when the scene has none.")]
        [SerializeField] bool addMissingListeners = true;
        [SerializeField] float listenerGain = 1f;

        GameFeelHub _hookedHub;
        bool _listenersChecked;
        float _nextListenerCheck;
        int _flip = 1;

        public GameFeelHub Hub { get => hub; set => hub = value; }
        public CinemachineImpulseSource FrameImpulse { get => frameImpulse; set => frameImpulse = value; }
        public CinemachineImpulseSource KickImpulse { get => kickImpulse; set => kickImpulse = value; }

        void OnEnable() => Hook();
        void OnDisable() => Unhook();

        void Hook()
        {
            Unhook();
            if (hub == null) hub = GameFeelHub.Instance;
            if (hub == null) return;
            hub.FrameHit += OnFrameHit;
            hub.Kicked += OnKicked;
            _hookedHub = hub;
        }

        void Unhook()
        {
            if (_hookedHub == null) return;
            _hookedHub.FrameHit -= OnFrameHit;
            _hookedHub.Kicked -= OnKicked;
            _hookedHub = null;
        }

        void Start()
        {
            // Runtime-created sources (scene not rebuilt yet).
            if (frameImpulse == null) frameImpulse = CreateSource("Impulse Frame", 0.35f, CinemachineImpulseDefinition.ImpulseShapes.Explosion);
            if (kickImpulse == null) kickImpulse = CreateSource("Impulse Kick", 0.15f, CinemachineImpulseDefinition.ImpulseShapes.Recoil);
        }

        CinemachineImpulseSource CreateSource(string objectName, float duration, CinemachineImpulseDefinition.ImpulseShapes shape)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<CinemachineImpulseSource>();
            ConfigureSource(source, duration, shape);
            return source;
        }

        void Update()
        {
            if (_hookedHub == null) Hook();
            if (!_listenersChecked && addMissingListeners && Time.unscaledTime >= _nextListenerCheck)
            {
                _nextListenerCheck = Time.unscaledTime + 1f;
                _listenersChecked = EnsureListeners(CameraRig.Instance, listenerGain) > 0;
            }
        }

        void OnFrameHit(Vector3 point, float speed)
        {
            float g = GameFeelMath.ImpactGain(speed, frameMinSpeed, frameFullSpeed, 0.35f);
            if (g <= 0f || frameImpulse == null) return;
            _flip = -_flip;
            // Mostly vertical jolt with a little sideways kick, in camera space (listener default).
            frameImpulse.GenerateImpulseWithVelocity(new Vector3(0.35f * _flip, -1f, 0f) * (frameForce * g));
        }

        void OnKicked(Vector3 position, float speed)
        {
            float g = GameFeelMath.ImpactGain(speed, kickMinSpeed, kickFullSpeed, 0.3f);
            if (g <= 0f || kickImpulse == null) return;
            kickImpulse.GenerateImpulseWithVelocity(new Vector3(0f, -0.6f, 1f) * (kickForce * g));
        }

        // ======================================================================================================
        // Setup helpers (also used by the scene build step)

        /// <summary>Configures an impulse source as a uniform (no distance falloff) impulse of <paramref name="shape"/>
        /// lasting <paramref name="duration"/> s (frame hit: Explosion, kick: Recoil).</summary>
        public static void ConfigureSource(CinemachineImpulseSource source, float duration,
                                           CinemachineImpulseDefinition.ImpulseShapes shape)
        {
            if (source == null) return;
            if (source.ImpulseDefinition == null) source.ImpulseDefinition = new CinemachineImpulseDefinition();
            var def = source.ImpulseDefinition;
            def.ImpulseChannel = Channel;
            def.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
            def.ImpulseShape = shape;
            def.ImpulseDuration = Mathf.Max(0.05f, duration);
        }

        /// <summary>
        /// Adds (or keeps) a <see cref="CinemachineImpulseListener"/> on every camera of <paramref name="rig"/>
        /// (Overview, Aim, Flight, Goal). Returns the number of cameras that have one afterwards.
        /// </summary>
        public static int EnsureListeners(CameraRig rig, float gain = 1f)
        {
            if (rig == null) return 0;
            int count = 0;
            for (int i = 0; i < CameraNames.Length; i++)
            {
                var cam = rig.Get(CameraNames[i]);
                if (cam == null) continue;
                EnsureListener(cam, gain);
                count++;
            }
            return count;
        }

        public static CinemachineImpulseListener EnsureListener(CinemachineCamera cam, float gain = 1f)
        {
            if (cam == null) return null;
            var listener = cam.GetComponent<CinemachineImpulseListener>();
            if (listener == null) listener = cam.gameObject.AddComponent<CinemachineImpulseListener>();
            // Set explicitly: a listener added at runtime does not run Reset(), so its channel mask would be 0.
            listener.ChannelMask = Channel;
            listener.Gain = gain;
            listener.UseCameraSpace = true;
            return listener;
        }
    }
}
