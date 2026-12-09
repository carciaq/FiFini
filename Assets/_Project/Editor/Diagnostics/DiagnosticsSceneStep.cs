using Fifini.Runtime.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Diagnostics
{
    /// <summary>
    /// D · 1000: performance and quality. Writes the Low/High URP assets (<see cref="QualityPipelineAssets"/>), turns
    /// on Frame Timing Stats (CPU/GPU ms for the HUD and the benchmark), and adds a "Diagnostics" object under
    /// Simulation with the <see cref="QualityPresetApplier"/>, the <see cref="PerfHudSource"/> (F9) and the
    /// <see cref="BenchmarkRunner"/> (FiFini ▸ Benchmark, <c>-fifiniBenchmark</c>).
    /// </summary>
    public sealed class DiagnosticsSceneStep : ISceneBuildStep
    {
        public int Order => 1000;
        public string Name => "D Diagnostics (quality presets, perf HUD, benchmark)";

        public void Build(SceneBuildContext ctx)
        {
            PlayerSettings.enableFrameTimingStats = true;
            var (high, low) = QualityPipelineAssets.Ensure();

            var go = ctx.Create("Diagnostics", ctx.Simulation);
            var applier = go.AddComponent<QualityPresetApplier>();
            applier.HighPipeline = high;
            applier.LowPipeline = low;
            if (low == null)
                Debug.LogWarning("[FiFini] D: no Low URP asset; Low quality changes only grass, cloth and post-processing.");
            go.AddComponent<PerfHudSource>();
            go.AddComponent<BenchmarkRunner>();
        }
    }
}
