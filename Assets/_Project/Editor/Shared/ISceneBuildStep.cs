namespace Fifini.EditorTools
{
    /// <summary>
    /// One piece of the generated scene. Every workstream adds its own step class in its own folder
    /// (e.g. Editor/Cloth/FlagAndNetBuildStep.cs), so nobody edits a shared builder file.
    /// <see cref="SceneBuilder"/> discovers all implementations and runs them in <see cref="Order"/>.
    /// </summary>
    public interface ISceneBuildStep
    {
        /// <summary>Execution order. Reserved ranges: 0–99 core, 100–199 scene/pitch/lighting (B4),
        /// 200–299 cloth (B1), 300–399 ball (B2), 400–499 grass (B3), 500–599 shading (B5), 600–699 UI (B6),
        /// 700–799 player (C1), 800–899 set pieces (C2), 900–999 focus modes (C3),
        /// 1000–1099 diagnostics / quality / build (D).</summary>
        int Order { get; }

        string Name { get; }

        void Build(SceneBuildContext context);
    }
}
