using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Stadium
{
    public enum LightingMood
    {
        /// <summary>Afternoon sun, bright sky.</summary>
        Day,
        /// <summary>Dusk: dark sky, floodlights on (emissive lamp banks bloom).</summary>
        Floodlit,
    }

    /// <summary>
    /// Two lighting moods for the stadium. The directional light is the key light in both: the sun by day, the
    /// combined floodlight banks at night (cascaded soft shadows either way). Spot lights on the towers and the
    /// emissive lamp heads only matter at night. Press L to toggle (can be disabled), or call <see cref="Apply"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LightingPresets : MonoBehaviour
    {
        [Serializable]
        public sealed class Preset
        {
            public Color keyColor = Color.white;
            public float keyIntensity = 1.5f;
            public Vector3 keyEuler = new Vector3(40f, -35f, 0f);
            public float shadowStrength = 0.9f;
            public float skyExposure = 1.2f;
            public Color skyTint = new Color(0.5f, 0.5f, 0.5f);
            [ColorUsage(false, true)] public Color ambientSky = new Color(0.55f, 0.65f, 0.8f);
            [ColorUsage(false, true)] public Color ambientEquator = new Color(0.45f, 0.48f, 0.45f);
            [ColorUsage(false, true)] public Color ambientGround = new Color(0.18f, 0.22f, 0.14f);
            public Color fogColor = new Color(0.7f, 0.76f, 0.82f);
            public float fogDensity = 0.0012f;
            public float floodlightIntensity;
            public float lampEmission = 0.5f;
        }

        public Light key;
        public Light[] floodlights = new Light[0];
        public Renderer[] lampRenderers = new Renderer[0];
        public ReflectionProbe reflectionProbe;
        public Preset day = new Preset();
        public Preset floodlit = new Preset
        {
            keyColor = new Color(0.86f, 0.92f, 1f),
            keyIntensity = 1.25f,
            keyEuler = new Vector3(58f, 30f, 0f),
            shadowStrength = 0.8f,
            skyExposure = 0.18f,
            skyTint = new Color(0.35f, 0.38f, 0.5f),
            ambientSky = new Color(0.08f, 0.1f, 0.16f),
            ambientEquator = new Color(0.12f, 0.12f, 0.13f),
            ambientGround = new Color(0.06f, 0.07f, 0.05f),
            fogColor = new Color(0.1f, 0.11f, 0.14f),
            fogDensity = 0.0025f,
            floodlightIntensity = 1f,
            lampEmission = 12f,
        };
        [SerializeField] LightingMood mood = LightingMood.Day;
        [Tooltip("L toggles Day / Floodlit.")]
        [SerializeField] bool keyboardShortcut = true;
        [Tooltip("Spot-light intensity at floodlightIntensity = 1 (URP uses inverse-square falloff; towers are ~60 m away).")]
        [SerializeField] float floodlightCandela = 4000f;
        [SerializeField] Color lampColor = new Color(1f, 0.97f, 0.9f);

        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        static readonly int SkyExposure = Shader.PropertyToID("_Exposure");
        static readonly int SkyTint = Shader.PropertyToID("_SkyTint");

        MaterialPropertyBlock _block;
        bool _ownsSkyCopy;

        public LightingMood Mood => mood;

        public event Action<LightingMood> MoodChanged;

        void Awake()
        {
            // Work on a copy of the sky material at runtime so Play mode never edits the asset.
            if (Application.isPlaying && RenderSettings.skybox != null && !_ownsSkyCopy)
            {
                RenderSettings.skybox = new Material(RenderSettings.skybox);
                _ownsSkyCopy = true;
            }
        }

        void Start() => Apply(mood);

        void Update()
        {
            if (keyboardShortcut && SceneInput.LetterPressed('L'))
                Apply(mood == LightingMood.Day ? LightingMood.Floodlit : LightingMood.Day);
        }

        public void Toggle() => Apply(mood == LightingMood.Day ? LightingMood.Floodlit : LightingMood.Day);

        public void Apply(LightingMood newMood)
        {
            mood = newMood;
            var p = newMood == LightingMood.Day ? day : floodlit;

            if (key != null)
            {
                key.color = p.keyColor;
                key.intensity = p.keyIntensity;
                key.shadowStrength = p.shadowStrength;
                key.transform.rotation = Quaternion.Euler(p.keyEuler);
                RenderSettings.sun = key;
            }

            foreach (var l in floodlights)
            {
                if (l == null) continue;
                l.enabled = p.floodlightIntensity > 0.001f;
                l.intensity = floodlightCandela * p.floodlightIntensity;
            }

            if (_block == null) _block = new MaterialPropertyBlock();
            foreach (var r in lampRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetColor(EmissionColor, lampColor * p.lampEmission);
                r.SetPropertyBlock(_block);
            }

            // Only touch the sky material when it is our runtime copy (in edit mode the build step sets the asset).
            var sky = RenderSettings.skybox;
            if (sky != null && _ownsSkyCopy)
            {
                if (sky.HasProperty(SkyExposure)) sky.SetFloat(SkyExposure, p.skyExposure);
                if (sky.HasProperty(SkyTint)) sky.SetColor(SkyTint, p.skyTint);
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = p.ambientSky;
            RenderSettings.ambientEquatorColor = p.ambientEquator;
            RenderSettings.ambientGroundColor = p.ambientGround;
            RenderSettings.fog = p.fogDensity > 0f;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogColor = p.fogColor;
            RenderSettings.fogDensity = p.fogDensity;

            if (Application.isPlaying && reflectionProbe != null && reflectionProbe.mode == ReflectionProbeMode.Realtime)
                reflectionProbe.RenderProbe();

            MoodChanged?.Invoke(newMood);
        }
    }
}
