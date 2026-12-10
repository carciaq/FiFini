using Fifini.Core.Game;
using UnityEngine;

namespace Fifini.Runtime.Game.Feel
{
    /// <summary>
    /// G3b: the game's sounds. Clip slots for every <see cref="GameFeelSound"/>; the scene step fills them from
    /// <c>Assets/_Project/Art/Audio/&lt;name&gt;.wav|ogg</c> (names: <see cref="GameFeelSynth.FileName"/>). An empty slot
    /// gets a placeholder synthesised once at start-up (<see cref="GameFeelSynth"/>), so the game has sound out of the box.
    /// <list type="bullet">
    /// <item>3D at the event point (small voice pool): kick, post/crossbar, bounce, net — louder with the impact speed.</item>
    /// <item>2D: crowd loop (a little louder while the ball flies), cheer on a goal, groan on a miss/save/post, whistle when
    /// a level starts, UI click (<see cref="PlayUiClick"/> for the HUD/menus).</item>
    /// </list>
    /// Pitch follows the slow motion for the 3D sounds. No allocations after start-up.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        [SerializeField] GameFeelHub hub;

        [Header("Clips (empty = synthesised placeholder)")]
        [SerializeField] AudioClip kick;
        [SerializeField] AudioClip net;
        [SerializeField] AudioClip post;
        [SerializeField] AudioClip bounce;
        [SerializeField] AudioClip crowdLoop;
        [SerializeField] AudioClip crowdCheer;
        [SerializeField] AudioClip crowdGroan;
        [SerializeField] AudioClip whistle;
        [SerializeField] AudioClip uiClick;
        [SerializeField] bool synthesizeMissing = true;

        [Header("Mix")]
        [Range(0f, 1f)] [SerializeField] float masterVolume = 1f;
        [Range(0f, 1f)] [SerializeField] float crowdVolume = 0.28f;
        [Range(0f, 1f)] [SerializeField] float crowdFlightVolume = 0.42f;
        [Range(0f, 1f)] [SerializeField] float crowdPausedVolume = 0.1f;
        [Range(0f, 1f)] [SerializeField] float cheerVolume = 0.9f;
        [Range(0f, 1f)] [SerializeField] float groanVolume = 0.6f;
        [Range(0f, 1f)] [SerializeField] float whistleVolume = 0.45f;
        [Range(0f, 1f)] [SerializeField] float kickVolume = 0.9f;
        [Range(0f, 1f)] [SerializeField] float netVolume = 0.8f;
        [Range(0f, 1f)] [SerializeField] float postVolume = 1f;
        [Range(0f, 1f)] [SerializeField] float bounceVolume = 0.55f;
        [Range(0f, 1f)] [SerializeField] float uiVolume = 0.6f;

        [Header("3D voices")]
        [Range(1, 8)] [SerializeField] int voices = 4;
        [Range(0f, 1f)] [SerializeField] float spatialBlend = 0.6f;
        [SerializeField] float minDistance = 6f;
        [SerializeField] float maxDistance = 120f;
        [Tooltip("Real seconds between two bounce sounds.")]
        [SerializeField] float bounceCooldown = 0.06f;

        readonly AudioClip[] _clips = new AudioClip[GameFeelSynth.All.Length];
        AudioSource _ui;
        AudioSource _crowd;
        AudioSource[] _voices;
        int _nextVoice;
        float _lastBounce = float.NegativeInfinity;
        GameFeelHub _hookedHub;
        bool _flying;

        public GameFeelHub Hub { get => hub; set => hub = value; }
        public float MasterVolume { get => masterVolume; set => masterVolume = Mathf.Clamp01(value); }

        // ======================================================================================================
        // Clip slots

        /// <summary>The serialized clip of a slot (null when empty; the runtime may use a placeholder instead).</summary>
        public AudioClip GetClip(GameFeelSound sound)
        {
            switch (sound)
            {
                case GameFeelSound.Kick: return kick;
                case GameFeelSound.Net: return net;
                case GameFeelSound.Post: return post;
                case GameFeelSound.Bounce: return bounce;
                case GameFeelSound.CrowdLoop: return crowdLoop;
                case GameFeelSound.CrowdCheer: return crowdCheer;
                case GameFeelSound.CrowdGroan: return crowdGroan;
                case GameFeelSound.Whistle: return whistle;
                case GameFeelSound.UiClick: return uiClick;
                default: return null;
            }
        }

        /// <summary>Sets a slot (scene step; at runtime it replaces the clip in use).</summary>
        public void SetClip(GameFeelSound sound, AudioClip clip)
        {
            switch (sound)
            {
                case GameFeelSound.Kick: kick = clip; break;
                case GameFeelSound.Net: net = clip; break;
                case GameFeelSound.Post: post = clip; break;
                case GameFeelSound.Bounce: bounce = clip; break;
                case GameFeelSound.CrowdLoop: crowdLoop = clip; break;
                case GameFeelSound.CrowdCheer: crowdCheer = clip; break;
                case GameFeelSound.CrowdGroan: crowdGroan = clip; break;
                case GameFeelSound.Whistle: whistle = clip; break;
                case GameFeelSound.UiClick: uiClick = clip; break;
            }
            int i = (int)sound;
            if (Application.isPlaying && i >= 0 && i < _clips.Length && clip != null)
            {
                _clips[i] = clip;
                if (sound == GameFeelSound.CrowdLoop && _crowd != null) StartCrowd();
            }
        }

        /// <summary>The clip actually played for <paramref name="sound"/> (file or placeholder), or null.</summary>
        public AudioClip ClipInUse(GameFeelSound sound)
        {
            int i = (int)sound;
            return i >= 0 && i < _clips.Length ? _clips[i] : null;
        }

        // ======================================================================================================
        // Lifecycle

        void Awake()
        {
            if (Instance == null) Instance = this;
            BuildClips();
            BuildSources();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            if (Instance == null) Instance = this;
            Hook();
            if (_crowd != null && !_crowd.isPlaying) StartCrowd();
        }

        void OnDisable()
        {
            Unhook();
            if (_crowd != null) _crowd.Stop();
        }

        void BuildClips()
        {
            foreach (var sound in GameFeelSynth.All)
            {
                var clip = GetClip(sound);
                if (clip == null && synthesizeMissing) clip = Synthesize(sound);
                _clips[(int)sound] = clip;
            }
        }

        static AudioClip Synthesize(GameFeelSound sound)
        {
            int rate = GameFeelSynth.DefaultSampleRate;
            float[] data = GameFeelSynth.Render(sound, rate);
            var clip = AudioClip.Create("placeholder_" + GameFeelSynth.FileName(sound), data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void BuildSources()
        {
            _ui = CreateSource("UI Audio", 0f);
            _crowd = CreateSource("Crowd Audio", 0f);
            _crowd.loop = true;
            _crowd.priority = 64;
            _voices = new AudioSource[Mathf.Clamp(voices, 1, 8)];
            for (int i = 0; i < _voices.Length; i++)
            {
                var v = CreateSource("Ball Audio " + i, spatialBlend);
                v.rolloffMode = AudioRolloffMode.Linear;
                v.minDistance = minDistance;
                v.maxDistance = Mathf.Max(minDistance + 1f, maxDistance);
                v.dopplerLevel = 0f;
                _voices[i] = v;
            }
        }

        AudioSource CreateSource(string objectName, float blend)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = blend;
            source.loop = false;
            return source;
        }

        void StartCrowd()
        {
            var clip = _clips[(int)GameFeelSound.CrowdLoop];
            if (_crowd == null || clip == null) return;
            _crowd.clip = clip;
            _crowd.volume = crowdVolume * masterVolume;
            // Random start point so the loop does not always begin the same way.
            _crowd.timeSamples = clip.samples > 1 ? Random.Range(0, clip.samples - 1) : 0;
            _crowd.Play();
        }

        void Hook()
        {
            Unhook();
            if (hub == null) hub = GameFeelHub.Instance;
            if (hub == null) return;
            hub.Kicked += OnKicked;
            hub.FrameHit += OnFrameHit;
            hub.Bounced += OnBounced;
            hub.NetHit += OnNetHit;
            hub.GoalScored += OnGoal;
            hub.ShotResolved += OnShotResolved;
            hub.PhaseChanged += OnPhaseChanged;
            _hookedHub = hub;
        }

        void Unhook()
        {
            if (_hookedHub == null) return;
            _hookedHub.Kicked -= OnKicked;
            _hookedHub.FrameHit -= OnFrameHit;
            _hookedHub.Bounced -= OnBounced;
            _hookedHub.NetHit -= OnNetHit;
            _hookedHub.GoalScored -= OnGoal;
            _hookedHub.ShotResolved -= OnShotResolved;
            _hookedHub.PhaseChanged -= OnPhaseChanged;
            _hookedHub = null;
        }

        void Update()
        {
            if (_hookedHub == null) Hook();
            if (_crowd == null) return;
            if (!_crowd.isPlaying && _crowd.clip == null) StartCrowd();

            bool paused = _hookedHub != null && _hookedHub.Paused;
            _flying = _hookedHub != null && _hookedHub.ShotInFlight;
            float target = (paused ? crowdPausedVolume : _flying ? crowdFlightVolume : crowdVolume) * masterVolume;
            _crowd.volume = Mathf.MoveTowards(_crowd.volume, target, Time.unscaledDeltaTime * 0.6f);
        }

        // ======================================================================================================
        // Playback

        /// <summary>Plays a 2D cue (UI, crowd reactions, whistle).</summary>
        public void Play(GameFeelSound sound, float volume = 1f)
        {
            var clip = ClipInUse(sound);
            if (clip == null || _ui == null || volume <= 0f) return;
            _ui.PlayOneShot(clip, Mathf.Clamp01(volume) * masterVolume);
        }

        /// <summary>Plays a 3D sound at <paramref name="position"/> on the next voice of the pool.</summary>
        public void PlayAt(GameFeelSound sound, Vector3 position, float volume)
        {
            var clip = ClipInUse(sound);
            if (clip == null || _voices == null || volume <= 0f) return;
            var v = _voices[_nextVoice];
            _nextVoice = (_nextVoice + 1) % _voices.Length;
            v.Stop();
            v.transform.position = position;
            v.clip = clip;
            v.volume = Mathf.Clamp01(volume) * masterVolume;
            v.pitch = SlowMotionPitch() * Random.Range(0.96f, 1.04f);
            v.Play();
        }

        public void PlayUiClick() => Play(GameFeelSound.UiClick, uiVolume);

        float SlowMotionPitch()
        {
            var settings = _hookedHub != null ? _hookedHub.Settings : null;
            float scale = settings != null && float.IsFinite(settings.TimeScale) ? settings.TimeScale : 1f;
            return Mathf.Lerp(0.7f, 1f, Mathf.Clamp01(scale));
        }

        // ======================================================================================================
        // Events

        void OnKicked(Vector3 position, float speed) =>
            PlayAt(GameFeelSound.Kick, position, kickVolume * GameFeelMath.ImpactGain(speed, 2f, 30f, 0.35f));

        void OnFrameHit(Vector3 point, float speed) =>
            PlayAt(GameFeelSound.Post, point, postVolume * GameFeelMath.ImpactGain(speed, 1f, 25f, 0.3f));

        void OnBounced(Vector3 point, float speed)
        {
            float g = GameFeelMath.ImpactGain(speed, 1.2f, 16f, 0.1f);
            if (g <= 0f || Time.unscaledTime - _lastBounce < bounceCooldown) return;
            _lastBounce = Time.unscaledTime;
            PlayAt(GameFeelSound.Bounce, point, bounceVolume * g);
        }

        void OnNetHit(Vector3 position, float speed) =>
            PlayAt(GameFeelSound.Net, position, netVolume * GameFeelMath.ImpactGain(speed, 1f, 25f, 0.25f));

        void OnGoal() => Play(GameFeelSound.CrowdCheer, cheerVolume);

        void OnShotResolved(ShotResult result)
        {
            if (!result.IsGoal) Play(GameFeelSound.CrowdGroan, groanVolume);
        }

        void OnPhaseChanged(GamePhase from, GamePhase to)
        {
            if (to == GamePhase.LevelIntro) Play(GameFeelSound.Whistle, whistleVolume);
        }
    }
}
