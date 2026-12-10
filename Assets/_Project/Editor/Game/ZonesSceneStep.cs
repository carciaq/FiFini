using Fifini.Runtime.Game;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Game
{
    /// <summary>
    /// Game · 1130 (G3c): the target-zone panel (<see cref="GoalZoneVisual"/>) under the Goal root, with the material
    /// <c>Rendering/Game/Zones/FifiniGoalZone.mat</c> (shader <c>Fifini/GoalZone</c>). The material is created once and
    /// reused on later builds, so tweaks made in the Inspector survive a rebuild (delete it to get the defaults back).
    /// The panel places and shows itself at runtime from the current level's zone; it has no collider and casts no shadow.
    /// </summary>
    public sealed class ZonesSceneStep : ISceneBuildStep
    {
        public int Order => 1130;
        public string Name => "Game zones (target-zone panel)";

        const string ShaderName = "Fifini/GoalZone";
        const string MaterialFolder = "Assets/_Project/Rendering/Game/Zones";
        const string MaterialPath = MaterialFolder + "/FifiniGoalZone.mat";

        public void Build(SceneBuildContext ctx)
        {
            var go = ctx.Create("Goal Zone", ctx.Goal != null ? ctx.Goal : ctx.Simulation);
            var visual = go.AddComponent<GoalZoneVisual>();
            visual.Material = LoadOrCreateMaterial();
            var renderer = go.GetComponent<MeshRenderer>();   // added with the component (RequireComponent)
            if (renderer != null)
            {
                renderer.sharedMaterial = visual.Material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;   // shown at runtime when a level has a zone
            }
        }

        static Material LoadOrCreateMaterial()
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[FiFini] Shader '{ShaderName}' not found: the target-zone panel stays hidden until it compiles.");
                return AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat != null)
            {
                if (mat.shader != shader)
                {
                    mat.shader = shader;
                    EditorUtility.SetDirty(mat);
                }
                return mat;
            }
            EnsureFolder(MaterialFolder);
            mat = new Material(shader) { name = "FifiniGoalZone", enableInstancing = true };
            AssetDatabase.CreateAsset(mat, MaterialPath);
            return mat;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
