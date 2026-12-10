using System.IO;
using Fifini.Runtime.Game;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fifini.EditorTools.Game
{
    /// <summary>
    /// Game · 1110 (G3a): the game UI — a "Game UI" object (under UI) with a <see cref="UIDocument"/> and the
    /// <see cref="GameHudController"/> that builds the menu, HUD, banners and overlays in code. The panel settings asset
    /// (<see cref="PanelSettingsPath"/>) is created once: scale with screen size, 1920×1080 reference, matched on height
    /// (same look at 16:9 and 21:9), runtime theme <see cref="ThemePath"/>. Also switches the
    /// <see cref="GameDirector"/> (Game · 1100) to the UI flow: no auto start from the menu, no IMGUI debug readout and
    /// no "click anywhere" confirm (the UI's buttons and cards call <see cref="GameDirector.Confirm"/>).
    /// </summary>
    public sealed class UIGameSceneStep : ISceneBuildStep
    {
        public const string Folder = "Assets/_Project/UI/Game";
        public const string StyleSheetPath = Folder + "/FifiniGame.uss";
        public const string ThemePath = Folder + "/FifiniGameTheme.tss";
        public const string PanelSettingsPath = Folder + "/FifiniGamePanelSettings.asset";

        public int Order => 1110;
        public string Name => "Game UI (menu, HUD, banners, pause)";

        public void Build(SceneBuildContext ctx)
        {
            var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            if (styleSheet == null)
                Debug.LogWarning($"[FiFini] Game UI: style sheet not found at {StyleSheetPath}; the UI will be unstyled.");

            var go = ctx.Create("Game UI", ctx.UI);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = LoadOrCreatePanelSettings();
            doc.sortingOrder = 10;
            var hud = go.AddComponent<GameHudController>();
            hud.StyleSheet = styleSheet;
            if (ctx.Get(SceneKeys.UIRoot) == null) ctx.Register(SceneKeys.UIRoot, go);

            var director = Object.FindFirstObjectByType<GameDirector>();
            if (director != null)
            {
                director.AutoStart = false;
                director.ShowDebugReadout = false;
                director.ClickToConfirm = false;
                EditorUtility.SetDirty(director);
            }
            else Debug.LogWarning("[FiFini] Game UI: no GameDirector in the scene (Game · 1100 step); the UI will wait for one at runtime.");
        }

        /// <summary>The game's runtime panel settings (created on first use; later tweaks in the asset are kept).</summary>
        public static PanelSettings LoadOrCreatePanelSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (settings != null)
            {
                if (settings.themeStyleSheet == null)
                {
                    settings.themeStyleSheet = LoadOrCreateTheme();
                    EditorUtility.SetDirty(settings);
                    AssetDatabase.SaveAssets();
                }
                return settings;
            }

            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "FifiniGamePanelSettings";
            settings.themeStyleSheet = LoadOrCreateTheme();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f;   // follow the screen height: 21:9 just gets more room at the sides
            EnsureFolder();
            AssetDatabase.CreateAsset(settings, PanelSettingsPath);
            AssetDatabase.SaveAssets();
            return settings;
        }

        /// <summary>The runtime theme (imports Unity's default runtime theme for fonts and base control styles).</summary>
        static ThemeStyleSheet LoadOrCreateTheme()
        {
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme != null) return theme;

            EnsureFolder();
            if (!File.Exists(ThemePath))
                File.WriteAllText(ThemePath, "@import url(\"unity-theme://default\");\n");
            AssetDatabase.ImportAsset(ThemePath, ImportAssetOptions.ForceSynchronousImport);
            theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme == null)
                Debug.LogWarning($"[FiFini] Game UI: runtime theme not found at {ThemePath}; text may not render.");
            return theme;
        }

        static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/UI")) AssetDatabase.CreateFolder("Assets/_Project", "UI");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/_Project/UI", "Game");
        }
    }
}
