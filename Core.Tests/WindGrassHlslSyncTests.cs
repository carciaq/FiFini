using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Fifini.Core.Grass;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>
    /// The grass shaders copy formulas from Fifini.Core.Grass and Fifini.Core.Wind. Unity can't run here, so this
    /// guards the text: constants in GrassCommon.hlsl must equal the C# ones, and the wind's magic numbers must
    /// appear in both NoiseWindField.cs and FifiniNoise.hlsl. (The numeric GPU parity test runs inside Unity.)
    /// </summary>
    public class WindGrassHlslSyncTests
    {
        static string ProjectFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets", "_Project")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "Assets", "_Project", relative));
        }

        static float HlslDefine(string source, string name)
        {
            var m = Regex.Match(source, @"#define\s+" + name + @"\s+([0-9.eE+-]+)");
            Assert.True(m.Success, $"{name} not defined");
            return float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        [Fact]
        public void GrassHlslConstantsMatchCore()
        {
            string hlsl = ProjectFile("Rendering/Grass/GrassCommon.hlsl");
            Assert.Equal(GrassBending.MaxBend, HlslDefine(hlsl, "FIFINI_GRASS_MAX_BEND"));
            Assert.Equal(GrassBending.DragResponse, HlslDefine(hlsl, "FIFINI_GRASS_DRAG_RESPONSE"));
            Assert.Equal(GrassBending.Overshoot, HlslDefine(hlsl, "FIFINI_GRASS_OVERSHOOT"));
            Assert.Equal(GrassBending.SwayLag, HlslDefine(hlsl, "FIFINI_GRASS_SWAY_LAG"));
            Assert.Equal(GrassLod.FadeStartFraction, HlslDefine(hlsl, "FIFINI_GRASS_FADE_START_FRACTION"));
        }

        [Fact]
        public void BendFormulaMatchesCore()
        {
            // The HLSL body of FifiniGrassBend must use the same formula as GrassBending.TipOffset.
            string hlsl = ProjectFile("Rendering/Grass/GrassCommon.hlsl");
            Assert.Contains("windNow.xz + FIFINI_GRASS_OVERSHOOT * (windNow.xz - windLagged.xz)", hlsl);
            Assert.Contains("FIFINI_GRASS_MAX_BEND * (1.0 - exp(-FIFINI_GRASS_DRAG_RESPONSE * speed2 / max(0.05, stiffness)))", hlsl);
            Assert.Contains("1.0 - t * t * (3.0 - 2.0 * t)", hlsl);     // DistanceFade smoothstep
        }

        [Fact]
        public void ShellShaderUsesSharedWindAndCoreConventions()
        {
            string shader = ProjectFile("Rendering/Grass/GrassShell.shader");
            Assert.Contains("Rendering/Shared/FifiniNoise.hlsl", shader);
            Assert.Contains("FifiniWind(", shader);
            Assert.Contains("FIFINI_GRASS_SWAY_LAG", shader);
            Assert.Contains("i.data.xy * (h * h)", shader);                // GrassBending.ShellOffset: quadratic in h
            Assert.DoesNotContain("FIFINI_SHADING", shader);
            Assert.DoesNotContain("FIFINI_SHADING", ProjectFile("Rendering/Grass/GrassLighting.hlsl"));
        }

        [Fact]
        public void WindLiteralsAppearInBothPorts()
        {
            string hlsl = ProjectFile("Rendering/Shared/FifiniNoise.hlsl");
            string cs = ProjectFile("Core/Wind/NoiseWindField.cs");
            foreach (var literal in new[] { "31.7", "17.3", "5.1", "1.7", "9.4", "1.6", "0.25" })
            {
                Assert.Contains(literal, hlsl);
                Assert.Contains(literal, cs);
            }
            Assert.Contains("FifiniFbm(float3(advected.x, advected.y + tEvo, advected.z), 3)", hlsl);
            Assert.Contains("FifiniFbm(float3(advected.z + 31.7, advected.y - tEvo, advected.x + 17.3), 2)", hlsl);
        }
    }
}
