using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Fifini.Core.Diagnostics;
using Fifini.Runtime.UI;
using UnityEngine;

namespace Fifini.Runtime.Diagnostics
{
    /// <summary>
    /// CPU / GPU frame time from <see cref="FrameTimingManager"/>, sampled once per frame and shared by the HUD and
    /// the benchmark. Needs Player Settings ▸ Frame Timing Stats (the Stage D scene step and build script turn it on);
    /// without it, or on a platform without GPU timings, the values are NaN.
    /// </summary>
    public static class FrameTimingSampler
    {
        static readonly FrameTiming[] Buffer = new FrameTiming[1];
        static int _frame = -1;

        public static float CpuMs { get; private set; } = float.NaN;
        public static float GpuMs { get; private set; } = float.NaN;

        /// <summary>Captures this frame's timings (no-op if already done this frame).</summary>
        public static void Sample()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, Buffer) > 0)
            {
                double cpu = Buffer[0].cpuFrameTime, gpu = Buffer[0].gpuFrameTime;
                CpuMs = cpu > 0.0 ? (float)cpu : float.NaN;
                GpuMs = gpu > 0.0 ? (float)gpu : float.NaN;
            }
            else
            {
                CpuMs = GpuMs = float.NaN;
            }
        }
    }

    /// <summary>
    /// Adds performance lines to B6's HUD (<see cref="IHudStatsSource"/>) while <see cref="DebugToggles.PerfHud"/> is
    /// on (F9): CPU/GPU frame ms, simulation steps per frame and ms, dropped steps, and the smoothed cost of every
    /// system (cloth flag / net / shirt, ball, grass, set pieces, player).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PerfHudSource : MonoBehaviour, IHudStatsSource
    {
        [Tooltip("Show the performance lines from the start (F9 toggles them).")]
        [SerializeField] bool startVisible;

        static readonly SimSystem[] Systems = (SimSystem[])System.Enum.GetValues(typeof(SimSystem));
        readonly StringBuilder _sb = new StringBuilder(256);

        void Awake()
        {
            if (startVisible) DebugToggles.PerfHud = true;
        }

        void Update()
        {
            FrameTimingSampler.Sample();
            if (DebugToggles.PerfHudKeyPressed())
            {
                DebugToggles.PerfHud = !DebugToggles.PerfHud;
                DebugToggles.NotifyChanged();
            }
        }

        public void CollectHudStats(HudStats stats)
        {
            if (!DebugToggles.PerfHud) return;
            var c = CultureInfo.InvariantCulture;
            stats.Extra.Add(new KeyValuePair<string, string>("frame",
                $"cpu {Ms(FrameTimingSampler.CpuMs)} · gpu {Ms(FrameTimingSampler.GpuMs)}"));

            var host = SimulationHost.Instance;
            long dropped = host != null && host.Clock != null ? host.Clock.DroppedSteps : 0;
            stats.Extra.Add(new KeyValuePair<string, string>("sim",
                $"{FifiniProfiling.LastSimSteps} steps · {FifiniProfiling.LastSimulationMs.ToString("F2", c)} ms · dropped {dropped}"));

            _sb.Clear();
            var t = FifiniProfiling.Timings;
            foreach (var system in Systems)
            {
                float ms = t.SmoothedMs(system);
                if (ms < 0.005f) continue;
                if (_sb.Length > 0) _sb.Append(" · ");
                _sb.Append(system.ToString()).Append(' ').Append(ms.ToString("F2", c));
            }
            stats.Extra.Add(new KeyValuePair<string, string>("ms", _sb.Length > 0 ? _sb.ToString() : "–"));
        }

        static string Ms(float v) => float.IsFinite(v) ? v.ToString("F1", CultureInfo.InvariantCulture) : "n/a";
    }
}
