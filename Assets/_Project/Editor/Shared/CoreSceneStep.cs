using Fifini.Runtime;
using UnityEngine;

namespace Fifini.EditorTools
{
    /// <summary>
    /// Stage A baseline: simulation host, a sun light, a broadcast-style camera and a placeholder ground.
    /// Workstream B4 replaces the placeholder ground and refines light/camera in its own steps (100–199):
    /// it may delete objects registered here, using the keys in <see cref="SceneKeys"/>.
    /// </summary>
    public sealed class CoreSceneStep : ISceneBuildStep
    {
        public int Order => 0;
        public string Name => "Core (host, sun, camera, placeholder ground)";

        public void Build(SceneBuildContext ctx)
        {
            var host = ctx.Create("SimulationHost", ctx.Simulation);
            host.AddComponent<SimulationHost>();
            ctx.Register(SceneKeys.SimulationHost, host);

            var sun = ctx.Create("Sun", ctx.Lighting);
            var light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.6f;
            light.color = new Color(1f, 0.96f, 0.9f);
            light.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
            ctx.Register(SceneKeys.Sun, sun);
            RenderSettings.sun = light;

            var camGo = ctx.Create("Main Camera", ctx.Cameras);
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 600f;
            cam.fieldOfView = 40f;
            camGo.AddComponent<AudioListener>();
            // Elevated broadcast view of the penalty box and the +X corner.
            camGo.transform.position = new Vector3(14f, 13f, 30f);
            camGo.transform.LookAt(new Vector3(6f, 0f, 6f));
            ctx.Register(SceneKeys.MainCamera, camGo);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground (placeholder)";
            ground.transform.SetParent(ctx.Pitch, false);
            // Plane primitive is 10×10 m; cover the modelled area (68 × 40 m, plus margins).
            ground.transform.position = new Vector3(0f, 0f, 18f);
            ground.transform.localScale = new Vector3(8f, 1f, 5f);
            var renderer = ground.GetComponent<Renderer>();
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            mat.color = new Color(0.18f, 0.42f, 0.2f);
            renderer.sharedMaterial = mat;
            ctx.Register(SceneKeys.Ground, ground);
        }
    }
}
