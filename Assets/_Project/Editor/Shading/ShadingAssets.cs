using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Shading
{
    /// <summary>Paths of B5's shaders (Assets/_Project/Rendering/Shading).</summary>
    public static class ShadingAssets
    {
        public const string Folder = "Assets/_Project/Rendering/Shading";
        public const string ShadedShaderPath = Folder + "/FifiniShaded.shader";
        public const string WireframeShaderPath = Folder + "/FifiniWireframe.shader";

        public static Shader ShadedShader => Load(ShadedShaderPath, "Fifini/Shaded");
        public static Shader WireframeShader => Load(WireframeShaderPath, "Fifini/Wireframe");

        static Shader Load(string path, string name)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null) shader = Shader.Find(name);
            if (shader == null) Debug.LogWarning($"[FiFini] Shader '{name}' not found at {path}.");
            return shader;
        }
    }
}
