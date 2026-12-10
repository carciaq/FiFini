using System;
using System.Collections.Generic;
using System.Linq;
using Fifini.Core.Diagnostics;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>Stage D: quality preset mapping, benchmark statistics and schedule, per-system timings.</summary>
    public class DQualityBenchmarkTests
    {
        // ---------------------------------------------------------------- quality presets

        [Fact]
        public void PresetForMapsTheLevel()
        {
            Assert.Equal(SimQuality.Low, SimQualityPreset.For(SimQuality.Low).Level);
            Assert.Equal(SimQuality.High, SimQualityPreset.For(SimQuality.High).Level);
            Assert.Same(SimQualityPreset.Shared(SimQuality.Low), SimQualityPreset.Shared(SimQuality.Low));
            Assert.Equal(SimQuality.Low, SimQualityPreset.Shared(SimQuality.Low).Level);
        }

        [Fact]
        public void LowNeverCostsMoreThanHigh()
        {
            var lo = SimQualityPreset.Low();
            var hi = SimQualityPreset.High();
            Assert.True(lo.Grass.ValidShellCount <= hi.Grass.ValidShellCount);
            Assert.True(lo.Grass.StrandsPerMetre <= hi.Grass.StrandsPerMetre);
            Assert.True(lo.Grass.ShellFadeDistance <= hi.Grass.ShellFadeDistance);
            Assert.True(lo.ClothIterationScale <= hi.ClothIterationScale);
            Assert.True(lo.ShirtIterationScale <= hi.ShirtIterationScale);
            Assert.True(lo.FlagResolutionScale <= hi.FlagResolutionScale);
            Assert.True(lo.NetCellSizeScale >= hi.NetCellSizeScale);           // bigger cells = fewer particles
            Assert.True(lo.ShadowDistance <= hi.ShadowDistance);
            Assert.True(lo.ValidCascades <= hi.ValidCascades);
            Assert.True(lo.ShadowResolution <= hi.ShadowResolution);
            Assert.False(lo.SoftShadows && !hi.SoftShadows);
            Assert.False(lo.DepthTexture && !hi.DepthTexture);
            Assert.True(lo.SoftShadowQuality <= hi.SoftShadowQuality);
            Assert.True(lo.ValidMsaa <= hi.ValidMsaa);
            Assert.True(lo.RenderScale <= hi.RenderScale);
            Assert.True(lo.AdditionalLightsPerObject <= hi.AdditionalLightsPerObject);
            Assert.False(lo.Ssao && !hi.Ssao);
            Assert.False(lo.PostExtras && !hi.PostExtras);
        }

        [Fact]
        public void HighIsTheIdentityForCloth()
        {
            var hi = SimQualityPreset.High();
            Assert.Equal(12, hi.ScaledFlagResolution(12));
            Assert.Equal(0.25f, hi.ScaledNetCellSize(0.25f));
            Assert.Equal(10, SimQualityPreset.ScaledIterations(10, hi.ClothIterationScale));
        }

        [Theory]
        [InlineData(12, 9)]
        [InlineData(2, 2)]
        [InlineData(40, 30)]
        [InlineData(-3, 2)]
        public void FlagResolutionIsScaledAndClamped(int input, int expected)
        {
            Assert.Equal(expected, SimQualityPreset.Low().ScaledFlagResolution(input));
        }

        [Fact]
        public void NetCellSizeStaysInTheComponentsRange()
        {
            var lo = SimQualityPreset.Low();
            Assert.Equal(0.35f, lo.ScaledNetCellSize(0.25f), 4);
            Assert.Equal(0.6f, lo.ScaledNetCellSize(0.55f), 4);
            Assert.InRange(lo.ScaledNetCellSize(float.NaN), 0.12f, 0.6f);
            Assert.InRange(lo.ScaledNetCellSize(-1f), 0.12f, 0.6f);
        }

        [Theory]
        [InlineData(10, 0.6f, 6)]
        [InlineData(1, 0.1f, 1)]
        [InlineData(60, 2f, 64)]
        [InlineData(8, float.NaN, 8)]
        [InlineData(8, -1f, 8)]
        public void IterationsAreScaledAndClamped(int iterations, float scale, int expected)
        {
            Assert.Equal(expected, SimQualityPreset.ScaledIterations(iterations, scale));
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(3, 2)]
        [InlineData(4, 4)]
        [InlineData(7, 4)]
        [InlineData(16, 8)]
        public void MsaaIsAValidSampleCount(int requested, int expected)
        {
            Assert.Equal(expected, new SimQualityPreset { Msaa = requested }.ValidMsaa);
        }

        [Fact]
        public void LowGrassMatchesB3Profile()
        {
            Assert.Equal(Grass.GrassQualityProfile.Low().ShellCount, SimQualityPreset.Low().Grass.ShellCount);
            Assert.Equal(Grass.GrassQualityProfile.High().ShellCount, SimQualityPreset.High().Grass.ShellCount);
        }

        [Fact]
        public void HighIsTheGamePreset()
        {
            // G1d: one "Game" quality tuned for 60 fps (GAME_PLAN § 4).
            var hi = SimQualityPreset.High();
            Assert.Equal(2048, hi.ValidShadowResolution);
            Assert.Equal(2, hi.ValidCascades);
            Assert.InRange(hi.ShadowDistance, 50f, 70f);
            Assert.True(!hi.SoftShadows || hi.SoftShadowQuality == 1, "soft shadows low or off");
            Assert.False(hi.Ssao);
            Assert.InRange(hi.ValidMsaa, 1, 2);
            Assert.True(hi.Bloom);
            Assert.InRange(hi.AdditionalLightsPerObject, 1, 4);
            Assert.False(hi.DepthTexture);
            Assert.Equal(1f, hi.RenderScale);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(3, 2)]
        [InlineData(4, 4)]
        [InlineData(9, 4)]
        public void CascadesAreAValidCount(int requested, int expected)
        {
            Assert.Equal(expected, new SimQualityPreset { ShadowCascades = requested }.ValidCascades);
        }

        [Theory]
        [InlineData(2048, 2048)]
        [InlineData(3000, 2048)]
        [InlineData(100, 256)]
        [InlineData(99999, 8192)]
        public void ShadowResolutionIsAPowerOfTwoUrpAccepts(int requested, int expected)
        {
            Assert.Equal(expected, new SimQualityPreset { ShadowResolution = requested }.ValidShadowResolution);
        }

        [Fact]
        public void CascadeSplitIsClamped()
        {
            Assert.Equal(0.3f, SimQualityPreset.High().ValidCascade2Split, 5);
            Assert.Equal(0.95f, new SimQualityPreset { Cascade2Split = 3f }.ValidCascade2Split, 5);
            Assert.Equal(0.3f, new SimQualityPreset { Cascade2Split = float.NaN }.ValidCascade2Split, 5);
        }

        // ---------------------------------------------------------------- benchmark statistics

        [Fact]
        public void PercentilesUseNearestRank()
        {
            var sorted = Enumerable.Range(1, 100).Select(i => (float)i).ToList();
            Assert.Equal(95f, BenchmarkRecording.Percentile(sorted, 0.95f));
            Assert.Equal(99f, BenchmarkRecording.Percentile(sorted, 0.99f));
            Assert.Equal(100f, BenchmarkRecording.Percentile(sorted, 1f));
            Assert.Equal(1f, BenchmarkRecording.Percentile(sorted, 0f));
            Assert.True(float.IsNaN(BenchmarkRecording.Percentile(new List<float>(), 0.5f)));
        }

        [Fact]
        public void SummarySkipsMissingSamples()
        {
            var s = BenchmarkRecording.Summarize(new[] { 10f, float.NaN, 20f, 30f, float.PositiveInfinity });
            Assert.Equal(3, s.Count);
            Assert.Equal(20f, s.Average, 4);
            Assert.Equal(30f, s.Worst);
            var empty = BenchmarkRecording.Summarize(new[] { float.NaN });
            Assert.Equal(0, empty.Count);
            Assert.True(float.IsNaN(empty.Average));
        }

        [Fact]
        public void CsvHasOneRowPerFrameAndQuotesSegments()
        {
            var rec = new BenchmarkRecording();
            rec.Add(new BenchmarkFrame { Time = 0f, Segment = "penalty", FrameMs = 12.5f, CpuMs = 8f, GpuMs = float.NaN, SimSteps = 2 });
            rec.Add(new BenchmarkFrame { Time = 0.016f, Segment = "free kick, wall", FrameMs = 20f, CpuMs = 9f, GpuMs = 11f, SimSteps = 1 });
            var lines = rec.ToCsv().TrimEnd('\n').Split('\n');
            Assert.Equal(3, lines.Length);
            Assert.Equal(BenchmarkRecording.CsvHeader, lines[0]);
            Assert.Equal(BenchmarkRecording.CsvHeader.Split(',').Length, lines[1].Split(',').Length);
            Assert.Contains("\"free kick, wall\"", lines[2]);
            Assert.Contains("12.500,8.000,,2", lines[1]);   // missing GPU time = empty field

            Assert.EndsWith(",0,unknown", lines[1]);          // run columns: not editor, build type not set

            string summary = rec.SummaryText("High");
            Assert.Contains("frames over 16.7 ms: 1 / 2", summary);
            Assert.Contains("penalty:", summary);
        }

        [Fact]
        public void CsvRowsCarryEditorFlagAndBuildType()
        {
            var rec = new BenchmarkRecording { IsEditor = true, BuildType = "editor" };
            rec.Add(new BenchmarkFrame { Time = 0f, Segment = "penalty", FrameMs = 10f });
            var lines = rec.ToCsv().TrimEnd('\n').Split('\n');
            Assert.EndsWith("is_editor,build_type", lines[0]);
            Assert.EndsWith(",1,editor", lines[1]);
            Assert.Equal(lines[0].Split(',').Length, lines[1].Split(',').Length);
        }

        // ---------------------------------------------------------------- benchmark schedule

        [Theory]
        [InlineData(60f)]
        [InlineData(120f)]
        [InlineData(1f)]   // clamped to 10 s
        public void ScheduleLastsTheRequestedTime(float seconds)
        {
            var s = BenchmarkSchedule.Default(seconds);
            Assert.Equal(MathF.Max(10f, seconds), s.Duration, 3);
            for (int i = 1; i < s.Segments.Count; i++)
                Assert.Equal(s.Segments[i - 1].End, s.Segments[i].Start, 4);
        }

        [Fact]
        public void ScheduleCoversEverySetPieceIdleWindAndSlowMotion()
        {
            var s = BenchmarkSchedule.Default();
            var pieces = s.Segments.Where(x => x.Action == BenchmarkAction.SetPiece).Select(x => x.SetPiece).ToList();
            Assert.Contains(SetPieceType.Penalty, pieces);
            Assert.Contains(SetPieceType.Corner, pieces);
            Assert.Contains(s.Segments, x => x.SetPiece == SetPieceType.FreeKick && x.Wall);
            Assert.Contains(s.Segments, x => x.Action == BenchmarkAction.Idle && x.WindSpeed > 0f);
            Assert.Contains(s.Segments, x => x.Action == BenchmarkAction.SlowMotion && x.TimeScale < 1f);
            // Only the idle segment changes the wind; the others keep the current setting.
            Assert.All(s.Segments.Where(x => x.Action != BenchmarkAction.Idle), x => Assert.True(float.IsNaN(x.WindSpeed)));
        }

        [Fact]
        public void SegmentWindSpeedIsClampedOrKept()
        {
            var s = new BenchmarkSchedule();
            s.Add("a", BenchmarkAction.Idle, 1f, windSpeed: -3f);
            s.Add("b", BenchmarkAction.Idle, 1f, windSpeed: float.PositiveInfinity);
            s.Add("c", BenchmarkAction.Idle, 1f, windSpeed: 5f);
            Assert.Equal(0f, s.Segments[0].WindSpeed);
            Assert.True(float.IsNaN(s.Segments[1].WindSpeed));
            Assert.Equal(5f, s.Segments[2].WindSpeed);
        }

        [Fact]
        public void IndexAtFindsTheRunningSegment()
        {
            var s = BenchmarkSchedule.Default(60f);
            Assert.Equal(-1, s.IndexAt(-0.1f));
            Assert.Equal(0, s.IndexAt(0f));
            Assert.Equal(1, s.IndexAt(s.Segments[1].Start + 0.01f));
            Assert.Equal(s.Segments.Count, s.IndexAt(s.Duration + 1f));
        }

        // ---------------------------------------------------------------- per-system timings

        [Fact]
        public void SystemTimingsConvertTicksPerFrame()
        {
            var t = new SystemTimings { Smoothing = 1f };
            t.Add(SimSystem.ClothNet, 2000);
            t.Add(SimSystem.ClothNet, 1000);
            t.Add(SimSystem.Ball, 500);
            t.Add(SimSystem.Ball, -10);           // ignored
            t.EndFrame(1_000_000);                 // 1 tick = 1 µs
            Assert.Equal(3f, t.LastMs(SimSystem.ClothNet), 4);
            Assert.Equal(0.5f, t.LastMs(SimSystem.Ball), 4);
            Assert.Equal(3.5f, t.TotalLastMs, 4);
            t.EndFrame(1_000_000);                 // nothing this frame
            Assert.Equal(0f, t.LastMs(SimSystem.ClothNet));
        }

        [Fact]
        public void SystemTimingsSmoothTowardTheLastFrame()
        {
            var t = new SystemTimings { Smoothing = 0.5f };
            t.Add(SimSystem.Grass, 4000);
            t.EndFrame(1_000_000);
            Assert.Equal(2f, t.SmoothedMs(SimSystem.Grass), 4);
            t.Add(SimSystem.Grass, 4000);
            t.EndFrame(1_000_000);
            Assert.Equal(3f, t.SmoothedMs(SimSystem.Grass), 4);
        }
    }
}
