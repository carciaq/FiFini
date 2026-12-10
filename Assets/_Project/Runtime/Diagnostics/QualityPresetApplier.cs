using System.Collections.Generic;
using Fifini.Core.Settings;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.Runtime.Diagnostics
{
    /// <summary>
    /// Applies <see cref="SimSettings.Quality"/> (the UI's Quality dropdown) to rendering (Stage D). Simulation-side
    /// changes need nothing here: grass and cloth read the preset themselves (<see cref="SimQualityPreset"/>).
    /// <list type="bullet">
    /// <item>URP: swaps between two pipeline assets written by the editor step (High = FifiniURP = the "Game"
    /// preset, Low = FifiniURP_Low, cheaper still: shadow distance / cascades / map size, soft shadows, MSAA, light
    /// limit; neither uses SSAO). Swapping assets instead of editing one at runtime keeps the project's assets untouched
    /// in play mode.</item>
    /// <item>Post-processing: bloom and the grading extras are switched on the scene volumes' runtime profile
    /// copies (<see cref="Volume.profile"/>), never on the shared asset.</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class QualityPresetApplier : MonoBehaviour
    {
        [Tooltip("Pipeline asset for High (the project's default URP asset).")]
        [SerializeField] RenderPipelineAsset highPipeline;
        [Tooltip("Pipeline asset for Low (FifiniURP_Low, written by the Stage D scene step).")]
        [SerializeField] RenderPipelineAsset lowPipeline;
        [Tooltip("Apply the post-processing part of the preset to the scene's volumes.")]
        [SerializeField] bool applyVolumes = true;

        public RenderPipelineAsset HighPipeline { get => highPipeline; set => highPipeline = value; }
        public RenderPipelineAsset LowPipeline { get => lowPipeline; set => lowPipeline = value; }

        /// <summary>The level applied last (rendering side).</summary>
        public SimQuality Applied { get; private set; }

        bool _applied;
        bool _hadPipeline;
        RenderPipelineAsset _originalPipeline;
        readonly List<VolumeProfile> _profiles = new List<VolumeProfile>();

        void Awake()
        {
            // Remember what the project uses, to put it back when play mode ends (QualitySettings is a project asset).
            _originalPipeline = QualitySettings.renderPipeline;
            _hadPipeline = true;
        }

        void OnDestroy()
        {
            if (_hadPipeline && QualitySettings.renderPipeline != _originalPipeline)
                QualitySettings.renderPipeline = _originalPipeline;
        }

        void Update()
        {
            var host = SimulationHost.Instance;
            if (host == null || host.Settings == null) return;
            var level = host.Settings.Quality;
            if (_applied && level == Applied) return;
            Apply(level);
        }

        /// <summary>Applies the rendering part of <paramref name="level"/> now.</summary>
        public void Apply(SimQuality level)
        {
            var preset = SimQualityPreset.Shared(level);
            Applied = level;
            _applied = true;

            var target = level == SimQuality.Low ? lowPipeline : highPipeline;
            if (target != null && QualitySettings.renderPipeline != target)
            {
                QualitySettings.renderPipeline = target;
            }
            else if (target == null && level == SimQuality.Low)
            {
                Debug.LogWarning("[FiFini] Low quality: no Low URP asset assigned (run FiFini ▸ Build Scene); " +
                                 "only grass, cloth and post-processing change.", this);
            }

            if (applyVolumes) ApplyVolumes(preset);
        }

        void ApplyVolumes(SimQualityPreset preset)
        {
            _profiles.Clear();
            foreach (var volume in FindObjectsByType<Volume>(FindObjectsSortMode.None))
            {
                if (volume == null || !volume.HasInstantiatedProfile() && volume.sharedProfile == null) continue;
                var profile = volume.profile;   // runtime copy: the asset is never modified
                if (profile != null) _profiles.Add(profile);
            }
            foreach (var profile in _profiles)
            {
                SetActive<Bloom>(profile, preset.Bloom);
                SetActive<Vignette>(profile, preset.PostExtras);
                SetActive<WhiteBalance>(profile, preset.PostExtras);
                SetActive<ShadowsMidtonesHighlights>(profile, preset.PostExtras);
            }
        }

        static void SetActive<T>(VolumeProfile profile, bool active) where T : VolumeComponent
        {
            if (profile.TryGet<T>(out var component)) component.active = active;
        }
    }
}
