using System.Collections.Generic;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;

namespace Fifini.Core.Diagnostics
{
    /// <summary>What the benchmark does when a segment starts.</summary>
    public enum BenchmarkAction
    {
        /// <summary>Configure and kick the set piece <see cref="BenchmarkSegment.SetPiece"/>.</summary>
        SetPiece,
        /// <summary>Switch to <see cref="BenchmarkSegment.Focus"/>.</summary>
        Focus,
        /// <summary>Kick a set piece in slow motion (<see cref="BenchmarkSegment.TimeScale"/>), ball focus.</summary>
        SlowMotion,
        /// <summary>Enter the replay of the last kick.</summary>
        Replay,
    }

    /// <summary>One scripted part of the benchmark loop.</summary>
    public sealed class BenchmarkSegment
    {
        public string Name;
        public BenchmarkAction Action;
        /// <summary>Real seconds from the start of the run.</summary>
        public float Start;
        public float Duration;
        public SetPieceType SetPiece = SetPieceType.Penalty;
        public bool Wall;
        public FocusTarget Focus = FocusTarget.Full;
        public float TimeScale = 1f;

        public float End => Start + Duration;
    }

    /// <summary>
    /// The fixed benchmark loop: penalty, free kick with a wall, corner, each focus mode, slow motion, replay.
    /// Durations are real seconds and scale with the requested total, so the run always takes the same time and
    /// two runs (High / Low, before / after a change) compare frame by frame. Owned by Stage D.
    /// </summary>
    public sealed class BenchmarkSchedule
    {
        readonly List<BenchmarkSegment> _segments = new List<BenchmarkSegment>();

        public IReadOnlyList<BenchmarkSegment> Segments => _segments;

        public float Duration => _segments.Count == 0 ? 0f : _segments[_segments.Count - 1].End;

        /// <summary>Default loop. Weights are relative durations, scaled so the whole run lasts
        /// <paramref name="totalSeconds"/> (at least 10 s).</summary>
        public static BenchmarkSchedule Default(float totalSeconds = 60f)
        {
            var s = new BenchmarkSchedule();
            s.Add("penalty", BenchmarkAction.SetPiece, 6f, piece: SetPieceType.Penalty);
            s.Add("free kick + wall", BenchmarkAction.SetPiece, 6f, piece: SetPieceType.FreeKick, wall: true);
            s.Add("corner", BenchmarkAction.SetPiece, 6f, piece: SetPieceType.Corner);
            s.Add("focus flag", BenchmarkAction.Focus, 4f, focus: FocusTarget.Flag);
            s.Add("focus net", BenchmarkAction.Focus, 4f, focus: FocusTarget.Net);
            s.Add("focus player", BenchmarkAction.Focus, 4f, focus: FocusTarget.Player);
            s.Add("focus ball", BenchmarkAction.Focus, 4f, focus: FocusTarget.Ball);
            s.Add("focus grass", BenchmarkAction.Focus, 4f, focus: FocusTarget.Grass);
            s.Add("slow motion 0.25x", BenchmarkAction.SlowMotion, 8f, piece: SetPieceType.FreeKick, wall: true,
                  focus: FocusTarget.Ball, timeScale: 0.25f);
            s.Add("replay", BenchmarkAction.Replay, 8f);
            s.ScaleTo(totalSeconds);
            return s;
        }

        public void Add(string name, BenchmarkAction action, float duration, SetPieceType piece = SetPieceType.Penalty,
                        bool wall = false, FocusTarget focus = FocusTarget.Full, float timeScale = 1f)
        {
            float start = Duration;
            _segments.Add(new BenchmarkSegment
            {
                Name = name, Action = action, Start = start, Duration = System.Math.Max(0.1f, duration),
                SetPiece = piece, Wall = wall, Focus = focus,
                TimeScale = float.IsFinite(timeScale) ? System.Math.Clamp(timeScale, 0.05f, 1f) : 1f,
            });
        }

        /// <summary>Rescales every segment so the run lasts <paramref name="totalSeconds"/> (min 10 s).</summary>
        public void ScaleTo(float totalSeconds)
        {
            float total = Duration;
            if (total <= 0f) return;
            float target = float.IsFinite(totalSeconds) ? System.Math.Max(10f, totalSeconds) : 60f;
            float k = target / total;
            float start = 0f;
            foreach (var seg in _segments)
            {
                seg.Start = start;
                seg.Duration *= k;
                start += seg.Duration;
            }
        }

        /// <summary>Index of the segment running at <paramref name="time"/> (−1 before the start, Count after the end).</summary>
        public int IndexAt(float time)
        {
            if (_segments.Count == 0 || time < 0f) return -1;
            for (int i = 0; i < _segments.Count; i++)
                if (time < _segments[i].End) return i;
            return _segments.Count;
        }
    }
}
