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
            Assert.Equal(GrassLod.FarFadeFraction, HlslDefine(hlsl, "FIFINI_GRASS_FAR_FADE_FRACTION"));
            Assert.Equal(GrassLod.MaxWidthCompensation, HlslDefine(hlsl, "FIFINI_GRASS_MAX_WIDTH_COMPENSATION"));
            Assert.Equal(GrassBending.MaxBend, HlslDefine(hlsl, "FIFINI_GRASS_MAX_BEND"));
            Assert.Equal(GrassBending.DragResponse, HlslDefine(hlsl, "FIFINI_GRASS_DRAG_RESPONSE"));
            Assert.Equal(GrassBending.Overshoot, HlslDefine(hlsl, "FIFINI_GRASS_OVERSHOOT"));
            Assert.Equal(GrassBending.SwayLag, HlslDefine(hlsl, "FIFINI_GRASS_SWAY_LAG"));
            Assert.Equal(GrassBending.MaxTotalBend, HlslDefine(hlsl, "FIFINI_GRASS_MAX_TOTAL_BEND"));
        }

        [Fact]
        public void TrampleStampLiteralsMatchCore()
        {
            string hlsl = ProjectFile("Rendering/Grass/GrassCommon.hlsl");
            string cs = ProjectFile("Core/Wind/Grass/TrampleModel.cs");
            foreach (var literal in new[] { "0.5", "0.75", "0.6", "0.8", "0.2", "1e-4" })
            {
                Assert.Contains(literal, hlsl);
                Assert.Contains(literal, cs);
            }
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
