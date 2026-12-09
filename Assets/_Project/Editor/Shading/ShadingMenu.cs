using Fifini.Core.Settings;
using Fifini.Runtime.Shading;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Shading
{
    /// <summary>
    /// FiFini ▸ Shading menu:
    /// <list type="bullet">
    /// <item>Preview ▸ PBR / Flat / Gouraud / Phong: sets the global keyword in the editor (Scene view, edit mode).
    /// Fifini/* shaders follow it; URP Lit objects only change in play mode.</item>
    /// <item>Convert Selected Materials To Fifini Shaded: switches selected URP Lit material assets to Fifini/Shaded
    /// (values kept: same property names). Undo-able.</item>
    /// <item>Create Fifini Shaded Material: a new material asset next to the selection.</item>
    /// </list>
    /// </summary>
    public static class ShadingMenu
    {
        const string Root = "FiFini/Shading/";

        [MenuItem(Root + "Preview/PBR", priority = 500)] static void PreviewPbr() => Preview(ShadingMode.Pbr);
        [MenuItem(Root + "Preview/Flat", priority = 501)] static void PreviewFlat() => Preview(ShadingMode.Flat);
        [MenuItem(Root + "Preview/Gouraud", priority = 502)] static void PreviewGouraud() => Preview(ShadingMode.Gouraud);
        [MenuItem(Root + "Preview/Phong", priority = 503)] static void PreviewPhong() => Preview(ShadingMode.Phong);

        static void Preview(ShadingMode mode)
        {
            var switchers = Object.FindObjectsByType<ShadingModeSwitcher>(FindObjectsSortMode.None);
            foreach (var s in switchers)
            {
                Undo.RecordObject(s, "Shading preview");
                s.EditModePreview = mode;
                EditorUtility.SetDirty(s);
            }
            if (!Application.isPlaying || switchers.Length == 0) ShadingKeywords.Apply(mode);
            SceneView.RepaintAll();
            Debug.Log($"[FiFini] Shading preview: {mode}");
        }

        [MenuItem(Root + "Convert Selected Materials To Fifini Shaded", priority = 520)]
        static void ConvertSelected()
        {
            var shader = ShadingAssets.ShadedShader;
            if (shader == null) return;
            int converted = 0;
            foreach (var m in Selection.GetFiltered<Material>(SelectionMode.Assets))
            {
                if (!FifiniShadedMaterials.IsConvertible(m)) continue;
                var lit = new Material(m); // snapshot of the Lit settings for the keyword mapping
                Undo.RecordObject(m, "Convert to Fifini/Shaded");
                m.shader = shader;
                FifiniShadedMaterials.ApplyLitKeywords(lit, m);
                Object.DestroyImmediate(lit);
                EditorUtility.SetDirty(m);
                converted++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[FiFini] Converted {converted} material(s) to Fifini/Shaded.");
        }

        [MenuItem(Root + "Convert Selected Materials To Fifini Shaded", true)]
        static bool ConvertSelectedValidate()
        {
            foreach (var m in Selection.GetFiltered<Material>(SelectionMode.Assets))
                if (FifiniShadedMaterials.IsConvertible(m)) return true;
            return false;
        }

        [MenuItem(Root + "Create Fifini Shaded Material", priority = 521)]
        static void CreateMaterial()
        {
            var shader = ShadingAssets.ShadedShader;
            if (shader == null) return;
            string folder = "Assets/_Project/Rendering/Shading";
            var selected = Selection.activeObject;
            if (selected != null)
            {
                string path = AssetDatabase.GetAssetPath(selected);
                if (AssetDatabase.IsValidFolder(path)) folder = path;
                else if (!string.IsNullOrEmpty(path)) folder = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            }
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/FifiniShaded.mat");
            var m = FifiniShadedMaterials.Create(shader, new Color(0.8f, 0.8f, 0.8f), 0.5f, 0f);
            AssetDatabase.CreateAsset(m, assetPath);
            Selection.activeObject = m;
        }
    }
}
