using System.IO;
using Fifini.Core.Cloth;
using Fifini.Runtime.Cloth;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Cloth
{
    /// <summary>FiFini ▸ Cloth ▸ Create Preset Assets: writes the four Core presets as editable assets.</summary>
    public static class ClothPresetMenu
    {
        public const string Folder = "Assets/_Project/Rendering/Cloth/Presets";

        [MenuItem("FiFini/Cloth/Create Preset Assets", priority = 200)]
        public static void CreatePresetAssets()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                Directory.CreateDirectory(Folder);
                AssetDatabase.Refresh();
            }
            Write("NylonFlag", ClothPresets.NylonFlag());
            Write("GoalNet", ClothPresets.GoalNet());
            Write("CottonShirt", ClothPresets.CottonShirt());
            Write("WetShirt", ClothPresets.WetShirt());
            AssetDatabase.SaveAssets();
            Debug.Log($"[FiFini] Cloth presets written to {Folder}. Assign one to a cloth component's Preset Asset to use it.");
        }

        static void Write(string file, ClothSettings settings)
        {
            string path = $"{Folder}/{file}.asset";
            var asset = AssetDatabase.LoadAssetAtPath<ClothPresetAsset>(path);
            bool create = asset == null;
            if (create) asset = ScriptableObject.CreateInstance<ClothPresetAsset>();
            asset.CopyFrom(settings);
            if (create) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);
        }

        [MenuItem("FiFini/Cloth/Reset Cloths To Rest Pose", priority = 201)]
        public static void ResetCloths()
        {
            foreach (var c in Object.FindObjectsByType<ClothComponent>(FindObjectsSortMode.None)) c.ResetCloth();
        }
    }
}
