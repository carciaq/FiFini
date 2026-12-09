using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.EditorTools
{
    /// <summary>
    /// One-click project configuration: menu FiFini ▸ Setup ▸ Configure Project.
    /// Creates and assigns a URP asset (if the project has none) and sets the linear color space.
    /// Runs automatically once when the project opens without a render pipeline.
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        const string SettingsFolder = "Assets/_Project/Rendering/Settings";
        const string PipelinePath = SettingsFolder + "/FifiniURP.asset";
        const string RendererPath = SettingsFolder + "/FifiniURP_Renderer.asset";
        const string PostProcessDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";
        const string SessionKey = "Fifini.ProjectSetup.Checked";

        static ProjectSetup()
        {
            if (SessionState.GetBool(SessionKey, false)) return;
            SessionState.SetBool(SessionKey, true);
            EditorApplication.delayCall += () =>
            {
                if (GraphicsSettings.defaultRenderPipeline == null)
                {
                    Debug.Log("[FiFini] No render pipeline assigned: configuring URP automatically.");
                    Configure();
                }
            };
        }

        [MenuItem("FiFini/Setup/Configure Project", priority = 100)]
        public static void Configure()
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;

            var asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (asset == null) asset = CreatePipelineAsset();
            if (asset == null)
            {
                Debug.LogError("[FiFini] Could not create the URP asset. Create one manually: Assets ▸ Create ▸ " +
                               "Rendering ▸ URP Asset (with Universal Renderer), then assign it in Project Settings ▸ Graphics and Quality.");
                return;
            }

            GraphicsSettings.defaultRenderPipeline = asset;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, false);

            AssetDatabase.SaveAssets();
            Debug.Log($"[FiFini] Project configured: URP asset {AssetDatabase.GetAssetPath(asset)}, linear color space.");
        }

        static UniversalRenderPipelineAsset CreatePipelineAsset()
        {
            System.IO.Directory.CreateDirectory(SettingsFolder);
            AssetDatabase.Refresh();

            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            var ppData = AssetDatabase.LoadAssetAtPath<PostProcessData>(PostProcessDataPath);
            if (ppData != null) rendererData.postProcessData = ppData;
            else Debug.LogWarning("[FiFini] Default PostProcessData not found; post-processing may be disabled.");
            AssetDatabase.CreateAsset(rendererData, RendererPath);

            var asset = UniversalRenderPipelineAsset.Create(rendererData);
            asset.shadowDistance = 90f;
            asset.shadowCascadeCount = 4;
            asset.msaaSampleCount = 4;
            AssetDatabase.CreateAsset(asset, PipelinePath);
            AssetDatabase.SaveAssets();
            return asset;
        }
    }
}
