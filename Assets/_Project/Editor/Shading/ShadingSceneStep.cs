using Fifini.Core.Settings;
using Fifini.Runtime.Shading;

namespace Fifini.EditorTools.Shading
{
    /// <summary>
    /// B5 · 500: the shading-mode switch (global keyword from SimSettings.Shading, URP Lit objects shown with
    /// Fifini/Shaded copies in the classic modes) and the barycentric wireframe overlay (DebugOverlays.Wireframe).
    /// Both reference their shaders so player builds include them.
    /// </summary>
    public sealed class ShadingSceneStep : ISceneBuildStep
    {
        public int Order => 500;
        public string Name => "B5 Shading (mode switch, wireframe overlay)";

        public void Build(SceneBuildContext ctx)
        {
            var go = ctx.Create("Shading", ctx.Simulation);

            var switcher = go.AddComponent<ShadingModeSwitcher>();
            switcher.ShadedShader = ShadingAssets.ShadedShader;
            switcher.EditModePreview = ShadingMode.Pbr;

            var wire = go.AddComponent<WireframeOverlay>();
            wire.WireframeShader = ShadingAssets.WireframeShader;
        }
    }
}
