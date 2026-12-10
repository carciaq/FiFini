using System;
using System.Globalization;
using System.IO;
using Fifini.Core.Cloth;
using Fifini.Core.Diagnostics;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Fifini.Runtime.Grass;
using Fifini.Runtime.Replay;
using Fifini.Runtime.SetPieces;
using UnityEngine;

namespace Fifini.Runtime.Diagnostics
{
    /// <summary>
    /// Scripted performance run (Stage D, PLAN step 53). Plays <see cref="BenchmarkSchedule.Default"/> — penalty,
    /// free kick with a wall, corner, every focus mode, slow motion, replay — for a fixed real duration and records
    /// one <see cref="BenchmarkFrame"/> per frame: frame / CPU / GPU ms, simulation steps and ms, cloth particles and
    /// springs, grass blades, shot-solver simulations. At the end it writes
    /// <c>FiFini-benchmark-&lt;quality&gt;-&lt;time&gt;.csv</c> and <c>.txt</c> (summary) to
    /// <see cref="Application.persistentDataPath"/> and logs both paths.
    ///
    /// Start it from the editor (FiFini ▸ Benchmark), or in a build with
    /// <c>-fifiniBenchmark [-fifiniQuality Low|High] [-fifiniBenchmarkSeconds 60]</c>; a build started that way quits
    /// when the run is over.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BenchmarkRunner : MonoBehaviour
    {
        public const string Argument = "-fifiniBenchmark";
        public const string QualityArgument = "-fifiniQuality";
        public const string SecondsArgument = "-fifiniBenchmarkSeconds";

        [SerializeField] float durationSeconds = 60f;
        [Tooltip("Real seconds to wait after a set piece is configured before kicking (the director re-places the ball).")]
        [SerializeField] float kickDelay = 0.4f;
        [Tooltip("Frames ignored at the start (shader warm-up, first allocations).")]
        [SerializeField] int warmupFrames = 30;

        public static BenchmarkRunner Instance { get; private set; }

        /// <summary>Raised when a run ends: (csv path, summary text). The editor menu uses it to leave play mode.</summary>
        public static event Action<string, string> Finished;

        public bool Running { get; private set; }
        public string LastCsvPath { get; private set; }
        public string LastSummary { get; private set; }

        BenchmarkSchedule _schedule;
        BenchmarkRecording _recording;
        SimQuality _quality;
        float _start;
        int _segment = -1;
        float _kickAt = float.NaN;
        int _frames;
        bool _quitWhenDone;

        // Restored after the run.
        SimQuality _savedQuality;
        FocusTarget _savedFocus;
        float _savedTimeScale;
        SetPieceType _savedType;
        bool _savedWall;

        SetPieceDirector _director;
        GrassSystem _grass;
        BallComponent _ball;

        void Awake()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            if (!DebugToggles.HasArgument(Argument)) return;
            float seconds = durationSeconds;
            var s = DebugToggles.ArgumentValue(SecondsArgument);
            if (s != null && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) seconds = v;
            var q = DebugToggles.ArgumentValue(QualityArgument);
            var level = string.Equals(q, "Low", StringComparison.OrdinalIgnoreCase) ? SimQuality.Low : SimQuality.High;
            _quitWhenDone = !Application.isEditor;
            Begin(level, seconds);
        }

        /// <summary>Starts a run at <paramref name="quality"/> lasting <paramref name="seconds"/> real seconds.</summary>
        public bool Begin(SimQuality quality, float seconds = -1f)
        {
            var host = SimulationHost.Instance;
            if (Running || host == null || host.Settings == null)
            {
                Debug.LogWarning("[FiFini] Benchmark: no SimulationHost (or already running).", this);
                return false;
            }
            var settings = host.Settings;
            _savedQuality = settings.Quality;
            _savedFocus = settings.Focus;
            _savedTimeScale = settings.TimeScale;
            _savedType = settings.SetPiece.Type;
            _savedWall = settings.SetPiece.WallEnabled;

            _quality = quality;
            settings.Quality = quality;
            settings.Paused = false;
            _schedule = BenchmarkSchedule.Default(seconds > 0f ? seconds : durationSeconds);
            _recording = new BenchmarkRecording((int)(_schedule.Duration * 144f))
            {
                IsEditor = Application.isEditor,
                BuildType = Application.isEditor ? "editor" : (Debug.isDebugBuild ? "development" : "release"),
            };
            _director = SetPieceDirector.Instance != null ? SetPieceDirector.Instance : FindFirstObjectByType<SetPieceDirector>();
            _grass = FindFirstObjectByType<GrassSystem>();
            _ball = FindFirstObjectByType<BallComponent>();
            _start = Time.unscaledTime;
            _segment = -1;
            _frames = 0;
            _kickAt = float.NaN;
            Running = true;
            Debug.Log($"[FiFini] Benchmark started: {quality}, {_schedule.Duration:F0} s, {_schedule.Segments.Count} segments.");
            return true;
        }

        void Update()
        {
            if (!Running) return;
            var host = SimulationHost.Instance;
            if (host == null || host.Settings == null) { Abort("the SimulationHost went away"); return; }

            float t = Time.unscaledTime - _start;
            int index = _schedule.IndexAt(t);
            if (index >= _schedule.Segments.Count) { Finish(); return; }
            if (index != _segment)
            {
                _segment = index;
                EnterSegment(_schedule.Segments[index], host.Settings);
            }
            if (!float.IsNaN(_kickAt) && Time.unscaledTime >= _kickAt)
            {
                _kickAt = float.NaN;
                if (_director != null) _director.Kick();
            }
        }

        void LateUpdate()
        {
            if (!Running || _segment < 0 || _segment >= _schedule.Segments.Count) return;
            FrameTimingSampler.Sample();
            if (++_frames <= warmupFrames) return;
            _recording.Add(CaptureFrame(Time.unscaledTime - _start, _schedule.Segments[_segment].Name));
        }

        BenchmarkFrame CaptureFrame(float time, string segment)
        {
            var f = new BenchmarkFrame
            {
                Time = time,
                Segment = segment,
                FrameMs = Time.unscaledDeltaTime * 1000f,
                CpuMs = FrameTimingSampler.CpuMs,
                GpuMs = FrameTimingSampler.GpuMs,
                SimSteps = FifiniProfiling.LastSimSteps,
                SimMs = FifiniProfiling.LastSimulationMs,
                GrassBlades = _grass != null && _grass.isActiveAndEnabled ? _grass.CandidateBlades : 0,
            };
            var host = SimulationHost.Instance;
            if (host != null)
            {
                var reps = host.Replayables;
                for (int i = 0; i < reps.Count; i++)
                {
                    if (reps[i] is ClothSystem cloth)
                    {
                        f.ClothParticles += cloth.ParticleCount;
                        f.ClothSprings += cloth.Springs.Count;
                    }
                }
            }
            var solution = _ball != null ? _ball.LastSolution : null;
            f.SolverIterations = solution != null ? solution.Iterations : 0;
            return f;
        }

        void EnterSegment(BenchmarkSegment seg, SimSettings s)
        {
            var replay = ReplayController.Instance;
            if (seg.Action != BenchmarkAction.Replay && replay != null && replay.InReplay) replay.ExitReplay();
            switch (seg.Action)
            {
                case BenchmarkAction.SetPiece:
                    s.Focus = FocusTarget.Full;
                    s.TimeScale = 1f;
                    ConfigureAndKick(s, seg.SetPiece, seg.Wall);
                    break;
                case BenchmarkAction.Focus:
                    s.Focus = seg.Focus;
                    s.TimeScale = 1f;
                    // Something moving in every close-up: a penalty (ball, net, player); flag and grass have the wind.
                    ConfigureAndKick(s, SetPieceType.Penalty, false);
                    break;
                case BenchmarkAction.SlowMotion:
                    s.Focus = seg.Focus;
                    s.TimeScale = seg.TimeScale;
                    ConfigureAndKick(s, seg.SetPiece, seg.Wall);
                    break;
                case BenchmarkAction.Replay:
                    s.Focus = FocusTarget.Full;
                    s.TimeScale = 1f;
                    _kickAt = float.NaN;
                    if (replay != null && !replay.InReplay) replay.EnterReplay();
                    break;
            }
        }

        void ConfigureAndKick(SimSettings s, SetPieceType type, bool wall)
        {
            if (_director != null) _director.ResetToSetup();
            s.SetPiece.Type = type;
            s.SetPiece.WallEnabled = wall;
            s.SetPiece.UseCrossTarget = false;
            s.SetPiece.GoalTarget = new System.Numerics.Vector2(0.85f, 0.75f);
            // The director moves the ball to the new type's default spot on its next Update; kick a little later.
            _kickAt = Time.unscaledTime + kickDelay;
        }

        void Finish()
        {
            Running = false;
            Restore();
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string baseName = $"FiFini-benchmark-{_quality}-{stamp}";
            string dir = Application.persistentDataPath;
            string csv = Path.Combine(dir, baseName + ".csv");
            string txt = Path.Combine(dir, baseName + ".txt");
            string summary = _recording.SummaryText($"{_quality} · {_recording.BuildType} · {Screen.width}x{Screen.height} · {SystemInfo.graphicsDeviceName}");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(csv, _recording.ToCsv());
                File.WriteAllText(txt, summary);
            }
            catch (Exception e)
            {
                Debug.LogError($"[FiFini] Benchmark: could not write the results to {dir}: {e.Message}", this);
            }
            LastCsvPath = csv;
            LastSummary = summary;
            Debug.Log(summary + $"CSV: {csv}\nSummary: {txt}");
            Finished?.Invoke(csv, summary);
            if (_quitWhenDone) Application.Quit();
        }

        void Abort(string reason)
        {
            Running = false;
            Debug.LogWarning($"[FiFini] Benchmark aborted: {reason}.", this);
        }

        void Restore()
        {
            var host = SimulationHost.Instance;
            var replay = ReplayController.Instance;
            if (replay != null && replay.InReplay) replay.ExitReplay();
            if (host == null || host.Settings == null) return;
            var s = host.Settings;
            s.Quality = _savedQuality;
            s.Focus = _savedFocus;
            s.TimeScale = _savedTimeScale;
            s.SetPiece.Type = _savedType;
            s.SetPiece.WallEnabled = _savedWall;
            if (_director != null) _director.ResetToSetup();
        }
    }
}
