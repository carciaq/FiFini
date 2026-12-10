using Fifini.Core.Settings;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// Tunes the URP asset created by <c>ProjectSetup</c> (same path) for the game (G1d): the "Game" quality preset
    /// (<see cref="SimQualityPreset.High"/>: 2048 shadow map, 2 cascades over 60 m, low soft shadows, MSAA 2×, no SSAO,
    /// no depth texture, at most 4 additional lights per object), HDR grading, reflection-probe blending, SRP batcher,
    /// and creates the global post-processing profile (bloom, ACES, colour grading, vignette). SSAO is switched off
    /// on the renderer (the feature is kept, inactive, if it exists). Idempotent: run by the scene build and by
    /// menu FiFini ▸ Setup ▸ Apply Stadium Render Settings.
    /// </summary>
    public static class RenderPipelineTuning
    {
        public const string PipelinePath = SceneAssets.SettingsFolder + "/FifiniURP.asset";
        public const string RendererPath = SceneAssets.SettingsFolder + "/FifiniURP_Renderer.asset";
        public const string VolumeProfilePath = SceneAssets.SettingsFolder + "/FifiniVolumeProfile.asset";
        const string SsaoTypeName = "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion";

        [MenuItem("FiFini/Setup/Apply Stadium Render Settings", priority = 110)]
        public static void ApplyFromMenu()
        {
            Apply();
            LoadOrCreateVolumeProfile();
            AssetDatabase.SaveAssets();
            Debug.Log("[FiFini] Stadium render settings applied.");
        }

        public static void Apply()
        {
            var asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (asset == null)
            {
                Debug.LogWarning("[FiFini] No URP asset found: run FiFini ▸ Setup ▸ Configure Project first.");
                return;
            }
            TunePipelineAsset(asset);

            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer == null)
            {
                Debug.LogWarning($"[FiFini] Renderer data not found at {RendererPath}; SSAO state not changed.");
                return;
            }
            SetSsao(renderer, SimQualityPreset.High().Ssao);
        }

        static void TunePipelineAsset(UniversalRenderPipelineAsset asset)
        {
            var preset = SimQualityPreset.High();   // the game preset
            var so = new SerializedObject(asset);
            SetBool(so, "m_SupportsHDR", true);
            SetInt(so, "m_ColorGradingMode", 1);              // HighDynamicRange
            SetInt(so, "m_ColorGradingLutSize", 32);
            SetBool(so, "m_MainLightShadowsSupported", true);
            SetFloat(so, "m_CascadeBorder", 0.15f);
            SetFloat(so, "m_ShadowDepthBias", 1f);
            SetFloat(so, "m_ShadowNormalBias", 0.8f);
            SetInt(so, "m_AdditionalLightsRenderingMode", 1);  // per pixel
            SetBool(so, "m_AdditionalLightShadowsSupported", false);
            SetBool(so, "m_ReflectionProbeBlending", true);
            SetBool(so, "m_ReflectionProbeBoxProjection", true);
            SetBool(so, "m_UseSRPBatcher", true);
            SetBool(so, "m_RequireOpaqueTexture", false);
            WritePreset(so, preset);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }

        /// <summary>Writes the URP part of a quality preset into a pipeline asset (shared with the Low asset writer).</summary>
        public static void WritePreset(SerializedObject so, SimQualityPreset p)
        {
            SetFloat(so, "m_ShadowDistance", p.ShadowDistance);
            SetInt(so, "m_ShadowCascadeCount", p.ValidCascades);
            SetFloat(so, "m_Cascade2Split", p.ValidCascade2Split);
            SetInt(so, "m_MainLightShadowmapResolution", p.ValidShadowResolution);
            SetBool(so, "m_SoftShadowsSupported", p.SoftShadows);
            SetInt(so, "m_SoftShadowQuality", System.Math.Clamp(p.SoftShadowQuality, 1, 3));
            SetInt(so, "m_MSAA", p.ValidMsaa);
            SetFloat(so, "m_RenderScale", p.RenderScale);
            SetInt(so, "m_AdditionalLightsPerObjectLimit", System.Math.Clamp(p.AdditionalLightsPerObject, 0, 8));
            SetBool(so, "m_RequireDepthTexture", p.DepthTexture);
        }

        /// <summary>Switches the SSAO renderer feature of <paramref name="data"/> on or off (never adds one).</summary>
        public static void SetSsao(UniversalRendererData data, bool active)
        {
            foreach (var f in data.rendererFeatures)
            {
                if (f == null || f.GetType().FullName != SsaoTypeName || f.isActive == active) continue;
                f.SetActive(active);
                EditorUtility.SetDirty(f);
                EditorUtility.SetDirty(data);
            }
        }

        /// <summary>Global post-processing profile. Created once; later builds keep the user's tweaks.</summary>
        public static VolumeProfile LoadOrCreateVolumeProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                SceneAssets.EnsureFolder(SceneAssets.SettingsFolder);
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "FifiniVolumeProfile";
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            if (!profile.Has<Tonemapping>())
            {
                var t = Add<Tonemapping>(profile);
                t.mode.Override(TonemappingMode.ACES);
            }
            if (!profile.Has<Bloom>())
            {
                var b = Add<Bloom>(profile);
                b.threshold.Override(1.1f);
                b.intensity.Override(0.35f);
                b.scatter.Override(0.65f);
            }
            if (!profile.Has<ColorAdjustments>())
            {
                var c = Add<ColorAdjustments>(profile);
                c.postExposure.Override(0.25f);
                c.contrast.Override(12f);
                c.saturation.Override(8f);
            }
            if (!profile.Has<WhiteBalance>())
            {
                var w = Add<WhiteBalance>(profile);
                w.temperature.Override(4f);
                w.tint.Override(2f);
            }
            if (!profile.Has<ShadowsMidtonesHighlights>())
            {
                var smh = Add<ShadowsMidtonesHighlights>(profile);
                // Slightly cool shadows, warm highlights: the usual broadcast grade.
                smh.shadows.Override(new Vector4(0.97f, 1f, 1.05f, 0f));
                smh.highlights.Override(new Vector4(1.04f, 1.01f, 0.97f, 0f));
            }
            if (!profile.Has<Vignette>())
            {
                var v = Add<Vignette>(profile);
                v.intensity.Override(0.18f);
                v.smoothness.Override(0.4f);
            }
            EditorUtility.SetDirty(profile);
            return profile;
        }

        static T Add<T>(VolumeProfile profile) where T : VolumeComponent
        {
            var c = profile.Add<T>(true);
            c.name = typeof(T).Name;
            c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(c, profile);
            return c;
        }

        static void SetBool(SerializedObject so, string name, bool v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.boolValue = v; else Missing(so, name);
        }

        static void SetInt(SerializedObject so, string name, int v)
        {
            var p = so.FindProperty(name);
            if (p == null) { Missing(so, name); return; }
            p.intValue = v; // for enums this writes the underlying value (not the declaration index)
        }

        static void SetFloat(SerializedObject so, string name, float v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.floatValue = v; else Missing(so, name);
        }

        static void Missing(SerializedObject so, string name) =>
            Debug.LogWarning($"[FiFini] Render setting '{name}' not found on {so.targetObject.name} (URP version change?).");
    }
}
