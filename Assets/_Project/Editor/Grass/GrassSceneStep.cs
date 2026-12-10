using Fifini.Runtime.Grass;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Grass
{
    /// <summary>
    /// Creates the shell grass around the goal and the penalty area (<see cref="GrassSystem"/>: one MeshRenderer, the
    /// mesh and material are built at runtime). Copies the mowing stripes from the pitch ground
    /// (<see cref="SceneKeys.Ground"/>, built by the pitch step at order 110).
    /// </summary>
    public sealed class GrassSceneStep : ISceneBuildStep
    {
        public const string Folder = "Assets/_Project/Rendering/Grass/";

        public int Order => 400;
        public string Name => "Grass (shell layers near the goal)";

        public void Build(SceneBuildContext ctx)
        {
            var go = ctx.Create("Grass", ctx.Pitch);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var grass = go.AddComponent<GrassSystem>();   // adds MeshFilter + MeshRenderer
            grass.shellShader = Load<Shader>("GrassShell.shader");

            var ground = ctx.Get(SceneKeys.Ground);
            var groundRenderer = ground != null ? ground.GetComponent<Renderer>() : null;
            if (groundRenderer != null) grass.pitchMaterial = groundRenderer.sharedMaterial;
            else Debug.Log("[FiFini] Grass: no pitch ground registered; the shells use default stripe values.");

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
