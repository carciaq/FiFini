using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// Tunes the URP asset created by <c>ProjectSetup</c> (same path) for the stadium: soft cascaded shadows over
    /// a long distance, HDR grading, reflection-probe blending, SSAO renderer feature, and creates the global
    /// post-processing profile (bloom, ACES, colour grading, vignette). Idempotent: run by the scene build and by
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
                Debug.LogWarning($"[FiFini] Renderer data not found at {RendererPath}; SSAO not added.");
                return;
            }
            EnsureSsao(renderer);
        }

        static void TunePipelineAsset(UniversalRenderPipelineAsset asset)
        {
            var so = new SerializedObject(asset);
            SetBool(so, "m_SupportsHDR", true);
            SetBool(so, "m_RequireDepthTexture", true);
            SetInt(so, "m_ColorGradingMode", 1);              // HighDynamicRange
            SetInt(so, "m_ColorGradingLutSize", 32);
            SetBool(so, "m_MainLightShadowsSupported", true);
            SetInt(so, "m_MainLightShadowmapResolution", 4096);
            SetFloat(so, "m_ShadowDistance", 160f);
            SetInt(so, "m_ShadowCascadeCount", 4);
            // Cascade ends at 6 / 20 / 60 / 160 m: crisp contact shadows near the ball, stand shadows far away.
            SetVector3(so, "m_Cascade4Split", new Vector3(0.0375f, 0.125f, 0.375f));
            SetFloat(so, "m_CascadeBorder", 0.15f);
            SetBool(so, "m_SoftShadowsSupported", true);
            SetInt(so, "m_SoftShadowQuality", 3);              // High
            SetFloat(so, "m_ShadowDepthBias", 1f);
            SetFloat(so, "m_ShadowNormalBias", 0.8f);
            SetInt(so, "m_AdditionalLightsRenderingMode", 1);  // per pixel
            SetInt(so, "m_AdditionalLightsPerObjectLimit", 8);
            SetBool(so, "m_ReflectionProbeBlending", true);
            SetBool(so, "m_ReflectionProbeBoxProjection", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }

        static void EnsureSsao(UniversalRendererData data)
        {
            ScriptableRendererFeature ssao = null;
            foreach (var f in data.rendererFeatures)
                if (f != null && f.GetType().FullName == SsaoTypeName) ssao = f;

            if (ssao == null)
            {
                var type = typeof(UniversalRendererData).Assembly.GetType(SsaoTypeName);
                if (type == null)
                {
                    Debug.LogWarning("[FiFini] URP SSAO feature type not found; add 'Screen Space Ambient Occlusion' " +
                                     $"to {RendererPath} by hand.");
                    return;
                }
                ssao = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
                ssao.name = "ScreenSpaceAmbientOcclusion";
                AssetDatabase.AddObjectToAsset(ssao, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(ssao, out string _, out long localId);

                // Same bookkeeping as URP's renderer data inspector ("Add Renderer Feature").
                var so = new SerializedObject(data);
                var features = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = ssao;
                if (map != null)
                {
                    map.arraySize++;
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                }
                so.ApplyModifiedPropertiesWithoutUndo();

                // Stadium-scale defaults (URP's defaults are tuned for small interiors).
                var fso = new SerializedObject(ssao);
                SetFloat(fso, "m_Settings.Intensity", 1.2f);
                SetFloat(fso, "m_Settings.Radius", 0.3f);
                SetFloat(fso, "m_Settings.DirectLightingStrength", 0.25f);
                SetFloat(fso, "m_Settings.Falloff", 120f);
                fso.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(ssao);
                Debug.Log("[FiFini] Added SSAO renderer feature to " + RendererPath);
            }
            ssao.SetActive(true);
            EditorUtility.SetDirty(data);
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

        static void SetVector3(SerializedObject so, string name, Vector3 v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.vector3Value = v; else Missing(so, name);
        }

        static void Missing(SerializedObject so, string name) =>
            Debug.LogWarning($"[FiFini] Render setting '{name}' not found on {so.targetObject.name} (URP version change?).");
    }
}
