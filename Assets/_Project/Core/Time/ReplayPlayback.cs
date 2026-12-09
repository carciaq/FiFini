using System;
using System.Collections.Generic;

namespace Fifini.Core.Time
{
    /// <summary>
    /// Playback cursor over a <see cref="ReplayRecorder"/>: enter replay, play at a time scale (0.05×–4×, real seconds
    /// × <see cref="Speed"/> = simulated seconds), pause, scrub, step frame by frame, jump between markers, and leave
    /// replay at the newest frame so the live simulation continues where it stopped. While <see cref="Active"/>, the
    /// caller keeps the simulation paused; every move restores the systems with <see cref="ReplayRecorder.Seek"/>.
    /// </summary>
    public sealed class ReplayPlayback
    {
        public const float MinSpeed = 0.05f;
        public const float MaxSpeed = 4f;

        float _speed = 0.5f;

        public ReplayPlayback(ReplayRecorder recorder)
        {
            Recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        }

        public ReplayRecorder Recorder { get; }

        /// <summary>True between <see cref="Enter"/> and <see cref="Exit"/>.</summary>
        public bool Active { get; private set; }

        /// <summary>True while the cursor advances on its own.</summary>
        public bool Playing { get; set; }

        /// <summary>Simulated seconds per real second while playing.</summary>
        public float Speed
        {
            get => _speed;
            set => _speed = float.IsFinite(value) ? System.Math.Clamp(value, MinSpeed, MaxSpeed) : _speed;
        }

        /// <summary>Restart from the oldest frame when the end is reached (otherwise stop there).</summary>
        public bool Loop { get; set; }

        /// <summary>Blend between frames (smooth slow motion) instead of showing whole recorded frames.</summary>
        public bool Interpolate { get; set; } = true;

        /// <summary>Simulated time shown.</summary>
        public float Cursor { get; private set; }

        /// <summary>Cursor position in the recorded range, 0..1.</summary>
        public float Normalized
        {
            get
            {
                float d = Recorder.Duration;
                return d > 0f ? System.Math.Clamp((Cursor - Recorder.OldestTime) / d, 0f, 1f) : 1f;
            }
        }

        /// <summary>Raised when the cursor moved and the systems were restored.</summary>
        public event Action<float> CursorChanged;

        /// <summary>
        /// Enters replay at <paramref name="startTime"/> (clamped; default the oldest frame). Returns false if nothing
        /// is recorded or the systems no longer match the recording.
        /// </summary>
        public bool Enter(IReadOnlyList<IReplayable> sources, float? startTime = null, bool play = true)
        {
            if (Recorder.IsEmpty) return false;
            Active = true;
            Playing = play;
            if (!SeekTo(sources, startTime ?? Recorder.OldestTime))
            {
                Active = false;
                Playing = false;
                return false;
            }
            return true;
        }

        /// <summary>Leaves replay, restoring the newest recorded frame exactly (the live state when replay began).</summary>
        public void Exit(IReadOnlyList<IReplayable> sources)
        {
            if (!Active) return;
            if (!Recorder.IsEmpty) Recorder.Seek(sources, Recorder.NewestTime, false);
            Cursor = Recorder.NewestTime;
            Active = false;
            Playing = false;
        }

        /// <summary>Moves the cursor to <paramref name="time"/> (clamped to the recorded range).</summary>
        public bool SeekTo(IReadOnlyList<IReplayable> sources, float time)
        {
            if (Recorder.IsEmpty) return false;
            if (float.IsNaN(time)) time = float.IsFinite(Cursor) ? Cursor : Recorder.OldestTime;   // Stage D: NaN guard
            float t = System.Math.Clamp(time, Recorder.OldestTime, Recorder.NewestTime);
            if (!Recorder.Seek(sources, t, Interpolate)) return false;
            Cursor = t;
            CursorChanged?.Invoke(Cursor);
            return true;
        }

        /// <summary>Moves to <paramref name="normalized"/> (0 = oldest, 1 = newest) of the recorded range.</summary>
        public bool SeekNormalized(IReadOnlyList<IReplayable> sources, float normalized) =>
            SeekTo(sources, Recorder.OldestTime + System.Math.Clamp(normalized, 0f, 1f) * Recorder.Duration);

        /// <summary>Pauses and moves by whole recorded frames (negative = back).</summary>
        public bool StepFrames(IReadOnlyList<IReplayable> sources, int frames)
        {
            if (Recorder.IsEmpty) return false;
            Playing = false;
            int i = Recorder.FrameIndexAt(Cursor);
            // If the cursor sits between frames, a step back first snaps to the frame at or before it.
            bool between = Recorder.FrameTime(i) < Cursor - 1e-6f;
            int target = frames < 0 && between ? i + frames + 1 : i + frames;
            target = System.Math.Clamp(target, 0, Recorder.Count - 1);
            float t = Recorder.FrameTime(target);
            if (!Recorder.Seek(sources, t, false)) return false;
            Cursor = t;
            CursorChanged?.Invoke(Cursor);
            return true;
        }

        public bool JumpToPreviousMarker(IReadOnlyList<IReplayable> sources)
        {
            if (!Recorder.TryGetPreviousMarker(Cursor, out var m)) return false;
            Playing = false;
            return SeekTo(sources, m.Time);
        }

        public bool JumpToNextMarker(IReadOnlyList<IReplayable> sources)
        {
            if (!Recorder.TryGetNextMarker(Cursor, out var m)) return false;
            Playing = false;
            return SeekTo(sources, m.Time);
        }

        /// <summary>
        /// Advances the cursor by <paramref name="realDeltaSeconds"/> × <see cref="Speed"/> while playing. At the end it
        /// loops or stops. Returns true if the systems were restored.
        /// </summary>
        public bool Advance(IReadOnlyList<IReplayable> sources, float realDeltaSeconds)
        {
            if (!Active || !Playing || Recorder.IsEmpty || !(realDeltaSeconds > 0f)) return false;
            float t = Cursor + realDeltaSeconds * Speed;
            if (t >= Recorder.NewestTime)
            {
                if (Loop && Recorder.Duration > 0f) t = Recorder.OldestTime + (t - Recorder.NewestTime) % Recorder.Duration;
                else { t = Recorder.NewestTime; Playing = false; }
            }
            return SeekTo(sources, t);
        }
    }
}
