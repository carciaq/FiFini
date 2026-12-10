using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Fifini.Core.Diagnostics
{
    /// <summary>One recorded frame of the benchmark.</summary>
    public struct BenchmarkFrame
    {
        /// <summary>Real seconds since the benchmark started.</summary>
        public float Time;
        /// <summary>Name of the scripted segment (penalty, free kick, focus ball, ...).</summary>
        public string Segment;
        /// <summary>Whole-frame time, ms (unscaled delta).</summary>
        public float FrameMs;
        /// <summary>CPU / GPU frame time from FrameTimingManager, ms (NaN when unavailable).</summary>
        public float CpuMs, GpuMs;
        /// <summary>Fixed simulation steps taken this frame.</summary>
        public int SimSteps;
        /// <summary>Total time spent in the simulation step this frame, ms.</summary>
        public float SimMs;
        public int ClothParticles, ClothSprings, GrassBlades, SolverIterations;
    }

    /// <summary>avg / p95 / p99 / worst of one series.</summary>
    public struct BenchmarkSummary
    {
        public int Count;
        public float Average, P95, P99, Worst;

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "avg {0:F2} · p95 {1:F2} · p99 {2:F2} · worst {3:F2} ms (n={4})",
                          Average, P95, P99, Worst, Count);
    }

    /// <summary>
    /// Collects benchmark frames and turns them into a CSV and summary lines. Pure C#, so the statistics are tested
    /// headless. Owned by Stage D.
    /// </summary>
    public sealed class BenchmarkRecording
    {
        readonly List<BenchmarkFrame> _frames;

        public BenchmarkRecording(int expectedFrames = 4096)
        {
            _frames = new List<BenchmarkFrame>(System.Math.Max(16, expectedFrames));
        }

        public IReadOnlyList<BenchmarkFrame> Frames => _frames;

        public void Add(in BenchmarkFrame frame) => _frames.Add(frame);

        public void Clear() => _frames.Clear();

        /// <summary>Summary of a series; non-finite samples (e.g. GPU time not supported) are skipped.</summary>
        public static BenchmarkSummary Summarize(IReadOnlyList<float> values)
        {
            var sorted = new List<float>(values.Count);
            double sum = 0;
            for (int i = 0; i < values.Count; i++)
            {
                float v = values[i];
                if (!float.IsFinite(v)) continue;
                sorted.Add(v);
                sum += v;
            }
            var s = new BenchmarkSummary { Count = sorted.Count };
            if (sorted.Count == 0)
            {
                s.Average = s.P95 = s.P99 = s.Worst = float.NaN;
                return s;
            }
            sorted.Sort();
            s.Average = (float)(sum / sorted.Count);
            s.P95 = Percentile(sorted, 0.95f);
            s.P99 = Percentile(sorted, 0.99f);
            s.Worst = sorted[sorted.Count - 1];
            return s;
        }

        /// <summary>Nearest-rank percentile of an ascending list (p in 0..1).</summary>
        public static float Percentile(IReadOnlyList<float> sortedAscending, float p)
        {
            int n = sortedAscending.Count;
            if (n == 0) return float.NaN;
            int rank = (int)MathF.Ceiling(System.Math.Clamp(p, 0f, 1f) * n);
            return sortedAscending[System.Math.Clamp(rank - 1, 0, n - 1)];
        }

        public BenchmarkSummary Summary(Func<BenchmarkFrame, float> selector, string segment = null)
        {
            var values = new List<float>(_frames.Count);
            foreach (var f in _frames)
                if (segment == null || f.Segment == segment) values.Add(selector(f));
            return Summarize(values);
        }

        /// <summary>Segment names in the order they first appear.</summary>
        public List<string> Segments()
        {
            var list = new List<string>();
            foreach (var f in _frames)
                if (f.Segment != null && !list.Contains(f.Segment)) list.Add(f.Segment);
            return list;
        }

        /// <summary>True when the run was recorded inside the Unity editor (much slower C# than a build).</summary>
        public bool IsEditor { get; set; }

        /// <summary>"editor", "development" or "release"; written on every CSV row.</summary>
        public string BuildType { get; set; } = "unknown";

        public const string CsvHeader =
            "time_s,segment,frame_ms,cpu_ms,gpu_ms,sim_steps,sim_ms,cloth_particles,cloth_springs,grass_blades,solver_iterations,is_editor,build_type";

        public string ToCsv()
        {
            string runColumns = (IsEditor ? "1" : "0") + "," + CsvField(BuildType ?? "unknown");
            var sb = new StringBuilder(64 + _frames.Count * 72);
            sb.Append(CsvHeader).Append('\n');
            var c = CultureInfo.InvariantCulture;
            foreach (var f in _frames)
            {
                sb.Append(f.Time.ToString("F4", c)).Append(',')
                  .Append(CsvField(f.Segment)).Append(',')
                  .Append(Num(f.FrameMs)).Append(',')
                  .Append(Num(f.CpuMs)).Append(',')
                  .Append(Num(f.GpuMs)).Append(',')
                  .Append(f.SimSteps.ToString(c)).Append(',')
                  .Append(Num(f.SimMs)).Append(',')
                  .Append(f.ClothParticles.ToString(c)).Append(',')
                  .Append(f.ClothSprings.ToString(c)).Append(',')
                  .Append(f.GrassBlades.ToString(c)).Append(',')
                  .Append(f.SolverIterations.ToString(c)).Append(',')
                  .Append(runColumns).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Human-readable summary: one line per series for the whole run, then frame time per segment.</summary>
        public string SummaryText(string title)
        {
            var sb = new StringBuilder();
            sb.Append("[FiFini] Benchmark ").Append(title).Append(" — ").Append(_frames.Count).Append(" frames\n");
            sb.Append("frame: ").Append(Summary(f => f.FrameMs)).Append('\n');
            sb.Append("cpu:   ").Append(Summary(f => f.CpuMs)).Append('\n');
            sb.Append("gpu:   ").Append(Summary(f => f.GpuMs)).Append('\n');
            sb.Append("sim:   ").Append(Summary(f => f.SimMs)).Append('\n');
            var steps = Summary(f => f.SimSteps);
            sb.Append("steps/frame: avg ").Append(steps.Average.ToString("F2", CultureInfo.InvariantCulture))
              .Append(" · worst ").Append(steps.Worst.ToString("F0", CultureInfo.InvariantCulture)).Append('\n');
            int over = 0;
            foreach (var f in _frames) if (f.FrameMs > 16.67f) over++;
            sb.Append("frames over 16.7 ms: ").Append(over).Append(" / ").Append(_frames.Count).Append('\n');
            foreach (var seg in Segments())
                sb.Append("  ").Append(seg).Append(": ").Append(Summary(f => f.FrameMs, seg)).Append('\n');
            return sb.ToString();
        }

        static string Num(float v) => float.IsFinite(v) ? v.ToString("F3", CultureInfo.InvariantCulture) : "";

        static string CsvField(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(new[] { ',', '"', '\n' }) < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
