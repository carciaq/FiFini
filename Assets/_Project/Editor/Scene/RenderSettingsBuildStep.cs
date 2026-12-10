using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>B4 · 100: URP tuning (game quality preset, no SSAO), global post-processing volume, procedural sky,
    /// camera post FX.</summary>
    public sealed class RenderSettingsBuildStep : ISceneBuildStep
    {
        public int Order => 100;
        public string Name => "B4 Render settings (URP game preset, volume, sky)";

        public void Build(SceneBuildContext ctx)
        {
            RenderPipelineTuning.Apply();

            var profile = RenderPipelineTuning.LoadOrCreateVolumeProfile();
            var volumeGo = ctx.Create("Global Volume", ctx.Lighting);
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 0f;
            volume.sharedProfile = profile;

            // Procedural sky until an HDRI is provided (swap RenderSettings.skybox for a Skybox/Cubemap material).
            var sky = SceneAssets.LoadOrCreateMaterial(SceneAssets.EnvironmentMaterials + "/Sky.mat", "Skybox/Procedural", m =>
            {
                SceneAssets.SetFloat(m, "_SunDisk", 2f);            // high quality sun disk
                SceneAssets.SetFloat(m, "_SunSize", 0.035f);
                SceneAssets.SetFloat(m, "_SunSizeConvergence", 6f);
                SceneAssets.SetFloat(m, "_AtmosphereThickness", 0.85f);
                SceneAssets.SetColor(m, "_SkyTint", new Color(0.5f, 0.52f, 0.56f));
                SceneAssets.SetColor(m, "_GroundColor", new Color(0.36f, 0.38f, 0.36f));
                SceneAssets.SetFloat(m, "_Exposure", 1.2f);
            });
            RenderSettings.skybox = sky;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;

            if (ctx.TryGet(SceneKeys.MainCamera, out var camGo) && camGo != null)
            {
                var cam = camGo.GetComponent<Camera>();
                if (cam != null)
                {
                    cam.farClipPlane = 1000f;
                    cam.allowHDR = true;
                    cam.allowMSAA = true;
                    var data = cam.GetUniversalAdditionalCameraData();
                    data.renderPostProcessing = true;
                    data.renderShadows = true;
                    data.dithering = true;
                    data.stopNaN = true;
                }
            }
        }
    }
}
