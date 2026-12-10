using Fifini.Core.Settings;
using Fifini.EditorTools.Stadium;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.EditorTools.Diagnostics
{
    /// <summary>
    /// Writes the URP side of the quality presets (Stage D) from <see cref="SimQualityPreset"/>:
    /// <list type="bullet">
    /// <item>High = the "Game" preset (G1d) = FifiniURP, with the High preset's MSAA / render scale / shadow values
    /// (no SSAO, no depth texture).</item>
    /// <item>Low = FifiniURP_Low, a copy of it with the cheaper Low values, using FifiniURP_Renderer_Low (a copy of the
    /// renderer data with SSAO switched off).</item>
    /// </list>
    /// The runtime (<c>QualityPresetApplier</c>) swaps <c>QualitySettings.renderPipeline</c> between the two.
    /// The Low pipeline asset is refreshed from the High one every build (it follows B4's tuning); the Low renderer is
    /// copied once, so its GUID and sub-assets stay stable in git.
    /// </summary>
    public static class QualityPipelineAssets
    {
        public const string LowPipelinePath = SceneAssets.SettingsFolder + "/FifiniURP_Low.asset";
        public const string LowRendererPath = SceneAssets.SettingsFolder + "/FifiniURP_Renderer_Low.asset";
        const string SsaoTypeName = "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion";

        [MenuItem("FiFini/Setup/Write Quality Preset Pipelines", priority = 120)]
        public static void EnsureFromMenu()
        {
            var (high, low) = Ensure();
            if (high != null && low != null) Debug.Log($"[FiFini] Quality pipelines: High = {AssetDatabase.GetAssetPath(high)}, Low = {LowPipelinePath}.");
        }

        /// <summary>Creates / refreshes both pipeline assets. Returns nulls (with a warning) if there is no URP asset.</summary>
        public static (UniversalRenderPipelineAsset high, UniversalRenderPipelineAsset low) Ensure()
        {
            var high = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (high == null) high = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(RenderPipelineTuning.PipelinePath);
            if (high == null)
            {
                Debug.LogWarning("[FiFini] Quality presets: no URP asset (run FiFini ▸ Setup ▸ Configure Project first).");
                return (null, null);
            }
            string highPath = AssetDatabase.GetAssetPath(high);
            SceneAssets.EnsureFolder(SceneAssets.SettingsFolder);

            // Low renderer: copy of B4's renderer data, SSAO off.
            var lowRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(LowRendererPath);
            if (lowRenderer == null)
            {
                if (AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RenderPipelineTuning.RendererPath) != null &&
                    AssetDatabase.CopyAsset(RenderPipelineTuning.RendererPath, LowRendererPath))
                    lowRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(LowRendererPath);
                if (lowRenderer == null)
                    Debug.LogWarning($"[FiFini] Quality presets: could not copy {RenderPipelineTuning.RendererPath}; " +
                                     "the Low pipeline keeps the High renderer (SSAO stays on).");
            }
            if (lowRenderer != null) SetSsao(LowRendererPath, SimQualityPreset.Low().Ssao);

            // Low pipeline: refreshed from High every time, then the Low values.
            var low = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(LowPipelinePath);
            if (low == null)
            {
                if (!AssetDatabase.CopyAsset(highPath, LowPipelinePath))
                {
                    Debug.LogWarning($"[FiFini] Quality presets: could not copy {highPath} to {LowPipelinePath}.");
                    return (high, null);
                }
                low = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(LowPipelinePath);
            }
            else
            {
                EditorUtility.CopySerialized(high, low);
            }
            low.name = "FifiniURP_Low";   // CopySerialized copies m_Name too

            var lso = new SerializedObject(low);
            if (lowRenderer != null)
            {
                var list = lso.FindProperty("m_RendererDataList");
                if (list != null)
                {
                    list.arraySize = 1;
                    list.GetArrayElementAtIndex(0).objectReferenceValue = lowRenderer;
                }
                SetInt(lso, "m_DefaultRendererIndex", 0);
            }
            Write(lso, SimQualityPreset.Low());
            lso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(low);

            var highRenderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RenderPipelineTuning.RendererPath);
            if (highRenderer != null) RenderPipelineTuning.SetSsao(highRenderer, SimQualityPreset.High().Ssao);

            var hso = new SerializedObject(high);
            Write(hso, SimQualityPreset.High());
            hso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(high);

            AssetDatabase.SaveAssets();
            return (high, low);
        }

        static void Write(SerializedObject so, SimQualityPreset p) => RenderPipelineTuning.WritePreset(so, p);

        static void SetSsao(string rendererPath, bool active)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(rendererPath))
            {
                if (o is ScriptableRendererFeature f && f.GetType().FullName == SsaoTypeName && f.isActive != active)
                {
                    f.SetActive(active);
                    EditorUtility.SetDirty(f);
                }
            }
        }

        static void SetInt(SerializedObject so, string name, int v)
        {
            var p = so.FindProperty(name);
            if (p != null) p.intValue = v; else Missing(so, name);
        }

        static void Missing(SerializedObject so, string name) =>
            Debug.LogWarning($"[FiFini] Quality presets: setting '{name}' not found on {so.targetObject.name} (URP version change?).");
    }
}
