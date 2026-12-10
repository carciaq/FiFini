using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Fifini.Core.Diagnostics;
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
    /// The developer perf HUD, toggled with F9 (<see cref="DebugToggles.PerfHud"/>): an IMGUI box in the top-left
    /// corner with fps / frame ms, simulation time and state, cloth particles and springs, grass blades, CPU/GPU frame
    /// ms, simulation steps per frame and ms, dropped steps, and the smoothed cost of every system (cloth flag / net /
    /// shirt, ball, grass, set pieces, player). Other components add lines through <see cref="IHudStatsSource"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PerfHudSource : MonoBehaviour, IHudStatsSource
    {
        [Tooltip("Show the perf HUD from the start (F9 toggles it).")]
        [SerializeField] bool startVisible;
        [Tooltip("Seconds between two refreshes of the text.")]
        [SerializeField] float refreshInterval = 0.25f;

        static readonly SimSystem[] Systems = (SimSystem[])System.Enum.GetValues(typeof(SimSystem));
        readonly StringBuilder _sb = new StringBuilder(256);
        readonly StringBuilder _text = new StringBuilder(512);
        readonly HudStatsCollector _collector = new HudStatsCollector();
        float _smoothedDt = 1f / 60f;
        float _nextRefresh;
        string _shown = "";
        GUIStyle _style;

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
            float dt = Time.unscaledDeltaTime;
            if (dt > 0f) _smoothedDt = Mathf.Lerp(_smoothedDt, dt, 0.1f);
            if (!DebugToggles.PerfHud || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + Mathf.Max(0.05f, refreshInterval);
            _shown = BuildText();
        }

        string BuildText()
        {
            var c = CultureInfo.InvariantCulture;
            _text.Clear();
            _text.Append((1f / Mathf.Max(1e-4f, _smoothedDt)).ToString("F0", c)).Append(" fps · ")
                 .Append((_smoothedDt * 1000f).ToString("F1", c)).Append(" ms");
            var host = SimulationHost.Instance;
            if (host == null || host.Clock == null || host.Settings == null)
            {
                _text.Append("\nno SimulationHost");
                return _text.ToString();
            }
            var clock = host.Clock;
            var settings = host.Settings;
            string state = settings.Paused ? "PAUSED"
                         : settings.TimeScale < 0.999f ? "SLOW " + settings.TimeScale.ToString("F2", c) + "x" : "LIVE";
            _text.Append("\nt ").Append(clock.Time.ToString("F2", c)).Append(" s · step ").Append(clock.StepCount)
                 .Append(" · ").Append(state);

            var stats = _collector.Collect(host.Replayables);
            _text.Append("\nparticles ").Append(stats.Particles.ToString("N0", c))
                 .Append(" · springs ").Append(stats.Springs.ToString("N0", c))
                 .Append(" · blades ").Append(stats.Blades > 0 ? stats.Blades.ToString("N0", c) : "-");
            foreach (var extra in stats.Extra) _text.Append('\n').Append(extra.Key).Append(' ').Append(extra.Value);
            return _text.ToString();
        }

        void OnGUI()
        {
            if (!DebugToggles.PerfHud || string.IsNullOrEmpty(_shown)) return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 13,
                    wordWrap = false,
                    padding = new RectOffset(8, 8, 6, 6),
                };
                _style.normal.textColor = Color.white;
            }
            var content = new GUIContent(_shown);
            Vector2 size = _style.CalcSize(content);
            GUI.Box(new Rect(10f, 10f, size.x, size.y), content, _style);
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
