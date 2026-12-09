using Fifini.Runtime.Grass;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Grass
{
    /// <summary>
    /// Creates the GPU grass system over the pitch (blades → shells → B4's ground) and the wind debug overlay.
    /// The ball (registered by B2 as <see cref="SceneKeys.Ball"/>, if present) tramples the grass.
    /// </summary>
    public sealed class GrassSceneStep : ISceneBuildStep
    {
        public const string Folder = "Assets/_Project/Rendering/Grass/";

        public int Order => 400;
        public string Name => "Grass (GPU blades, shells, trample map)";

        public void Build(SceneBuildContext ctx)
        {
            var go = ctx.Create("Grass", ctx.Pitch);
            var grass = go.AddComponent<GrassSystem>();
            grass.generateShader = Load<ComputeShader>("GrassGenerate.compute");
            grass.trampleShader = Load<ComputeShader>("GrassTrample.compute");
            grass.bladeShader = Load<Shader>("GrassBlade.shader");
            grass.shellShader = Load<Shader>("GrassShell.shader");

            var cam = ctx.Get(SceneKeys.MainCamera);
            if (cam != null) grass.targetCamera = cam.GetComponent<Camera>();

            var ball = ctx.Get(SceneKeys.Ball);
            if (ball != null) grass.trampleTargets.Add(ball.transform);
            else Debug.Log("[FiFini] Grass: no Ball registered yet; add a GrassStamper or a trample target later.");

            go.AddComponent<WindDebugOverlay>();
            ctx.Register(SceneKeys.Grass, go);
        }

        static T Load<T>(string file) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Folder + file);
            if (asset == null) throw new System.IO.FileNotFoundException($"Grass asset not found: {Folder}{file}");
            return asset;
        }
    }
}
