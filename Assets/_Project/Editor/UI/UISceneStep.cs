using Fifini.Runtime.Replay;
using Fifini.Runtime.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fifini.EditorTools.UI
{
    /// <summary>
    /// B6 · 600: the UI Toolkit document (control panel, replay timeline, HUD) with its panel settings, and the replay
    /// recorder. The panel settings asset is created once (Assets/_Project/UI/FifiniPanelSettings.asset) with the
    /// runtime theme <c>FifiniRuntimeTheme.tss</c>, scaled for 1920×1080.
    /// </summary>
    public sealed class UISceneStep : ISceneBuildStep
    {
        public const string Folder = "Assets/_Project/UI";
        public const string PanelPath = Folder + "/FifiniPanel.uxml";
        public const string ThemePath = Folder + "/FifiniRuntimeTheme.tss";
        public const string PanelSettingsPath = Folder + "/FifiniPanelSettings.asset";

        public int Order => 600;
        public string Name => "B6 UI (panel, timeline, HUD) and replay recorder";

        public void Build(SceneBuildContext ctx)
        {
            var replay = ctx.Create("Replay", ctx.Simulation);
            replay.AddComponent<ReplayController>();

            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(PanelPath);
            if (tree == null) throw new System.IO.FileNotFoundException($"UI layout not found: {PanelPath}");

            var go = ctx.Create("Fifini UI", ctx.UI);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = LoadOrCreatePanelSettings();
            doc.visualTreeAsset = tree;
            doc.sortingOrder = 10;
            go.AddComponent<FifiniUIController>();
            ctx.Register(SceneKeys.UIRoot, go);
        }

        /// <summary>The project's runtime panel settings (created on first use, user tweaks kept afterwards).</summary>
        public static PanelSettings LoadOrCreatePanelSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (settings != null)
            {
                if (settings.themeStyleSheet == null) settings.themeStyleSheet = LoadTheme();
                return settings;
            }

            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "FifiniPanelSettings";
            settings.themeStyleSheet = LoadTheme();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            AssetDatabase.CreateAsset(settings, PanelSettingsPath);
            AssetDatabase.SaveAssets();
            return settings;
        }

        static ThemeStyleSheet LoadTheme()
        {
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme == null)
                Debug.LogWarning($"[FiFini] Runtime theme not found at {ThemePath}; UI controls will be unstyled.");
            return theme;
        }
    }
}
