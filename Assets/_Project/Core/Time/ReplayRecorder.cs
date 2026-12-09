using System;
using System.Collections.Generic;

namespace Fifini.Core.Time
{
    /// <summary>
    /// Ring buffer of simulation snapshots for replay (plan step 13). A frame holds the state of every
    /// <see cref="IReplayable"/> at one simulated time, written with <see cref="IReplayable.WriteState"/>; the oldest
    /// frames are overwritten once <see cref="Capacity"/> is reached. <see cref="Seek"/> restores the systems to any
    /// recorded time, either the nearest earlier frame (exact) or a linear blend of the two frames around it (smooth
    /// slow-motion playback).
    ///
    /// The layout (which systems, in which order, with which <see cref="IReplayable.StateSize"/>) is fixed while frames
    /// are kept: if the set of systems changes, the buffer starts over (<see cref="LayoutChanged"/>). Markers (kick,
    /// net contact, bounce) are kept while the time they mark is still in the buffer.
    /// </summary>
    public sealed class ReplayRecorder
    {
        readonly float[] _times;
        float[] _data = Array.Empty<float>();
        float[] _scratch = Array.Empty<float>();
        string[] _ids = Array.Empty<string>();
        int[] _sizes = Array.Empty<int>();
        int[] _offsets = Array.Empty<int>();
        int _head;   // physical slot of the oldest frame
        readonly List<ReplayMarker> _markers = new List<ReplayMarker>();

        /// <param name="capacityFrames">Frames kept (e.g. 20 s × 60 Hz = 1200).</param>
        /// <param name="markerMergeWindow">Markers of the same kind closer than this (s) to the previous one are
        /// dropped, so a burst of contacts gives one marker.</param>
        public ReplayRecorder(int capacityFrames, float markerMergeWindow = 0.25f)
        {
            if (capacityFrames < 2) throw new ArgumentOutOfRangeException(nameof(capacityFrames), "Need at least 2 frames.");
            Capacity = capacityFrames;
            MarkerMergeWindow = MathF.Max(0f, markerMergeWindow);
            _times = new float[capacityFrames];
        }

        /// <summary>Maximum number of frames kept.</summary>
        public int Capacity { get; }

        /// <summary>Frames currently stored.</summary>
        public int Count { get; private set; }

        /// <summary>Floats per frame (sum of the state sizes).</summary>
        public int FrameSize { get; private set; }

        /// <summary>Number of systems in the current layout.</summary>
        public int SystemCount => _ids.Length;

        public bool IsEmpty => Count == 0;

        /// <summary>Simulated time of the oldest frame (0 if empty).</summary>
        public float OldestTime => Count > 0 ? _times[_head] : 0f;

        /// <summary>Simulated time of the newest frame (0 if empty).</summary>
        public float NewestTime => Count > 0 ? _times[Physical(Count - 1)] : 0f;

        public float Duration => Count > 0 ? NewestTime - OldestTime : 0f;

        /// <summary>Markers in time order (only those inside the recorded range).</summary>
        public IReadOnlyList<ReplayMarker> Markers => _markers;

        public float MarkerMergeWindow { get; set; }

        /// <summary>Increments whenever the layout changes and the buffer restarts.</summary>
        public int LayoutVersion { get; private set; }

        /// <summary>Raised when the set of systems changed and the recorded frames were dropped.</summary>
        public event Action LayoutChanged;

        /// <summary>Replay ids of the systems in the current layout, in recording order.</summary>
        public IReadOnlyList<string> SystemIds => _ids;

        // ---------- recording ----------

        /// <summary>
        /// Records the state of <paramref name="sources"/> at simulated time <paramref name="time"/>. A time not later
        /// than the newest frame (clock reset or rewind) clears the frames first.
        /// </summary>
        public void Record(IReadOnlyList<IReplayable> sources, float time)
        {
            if (sources == null) return;
            if (!float.IsFinite(time)) return;
            if (!LayoutMatches(sources)) ResetLayout(sources);
            if (FrameSize == 0) return;
            if (Count > 0 && time <= NewestTime) Clear();   // clock reset / rewind: start a new recording

            int slot;
            if (Count < Capacity)
            {
                slot = Physical(Count);
                Count++;
            }
            else
            {
                slot = _head;                       // overwrite the oldest
                _head = (_head + 1) % Capacity;
            }
            _times[slot] = time;
            int baseIndex = slot * FrameSize;
            for (int s = 0; s < sources.Count; s++)
                sources[s].WriteState(new Span<float>(_data, baseIndex + _offsets[s], _sizes[s]));

            PruneMarkers();
        }

        /// <summary>Drops all frames and markers (the layout is kept).</summary>
        public void Clear()
        {
            ClearFrames();
            _markers.Clear();
        }

        void ClearFrames()
        {
            Count = 0;
            _head = 0;
        }

        bool LayoutMatches(IReadOnlyList<IReplayable> sources)
        {
            if (sources.Count != _ids.Length) return false;
            for (int s = 0; s < sources.Count; s++)
            {
                var r = sources[s];
                if (r == null || r.ReplayId != _ids[s] || r.StateSize != _sizes[s]) return false;
            }
            return true;
        }

        void ResetLayout(IReadOnlyList<IReplayable> sources)
        {
            int n = sources.Count;
            _ids = new string[n];
            _sizes = new int[n];
            _offsets = new int[n];
            int size = 0;
            for (int s = 0; s < n; s++)
            {
                var r = sources[s];
                _ids[s] = r?.ReplayId;
                _sizes[s] = r != null ? System.Math.Max(0, r.StateSize) : 0;
                _offsets[s] = size;
                size += _sizes[s];
            }
            FrameSize = size;
            long total = (long)Capacity * size;
            if (total > int.MaxValue) throw new InvalidOperationException("Replay buffer too large: lower the capacity.");
            _data = new float[total];
            _scratch = new float[size];
            ClearFrames();
            _markers.Clear();
            LayoutVersion++;
            LayoutChanged?.Invoke();
        }

        // ---------- reading ----------

        int Physical(int logical) => (_head + logical) % Capacity;

        /// <summary>Simulated time of frame <paramref name="index"/> (0 = oldest).</summary>
        public float FrameTime(int index)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            return _times[Physical(index)];
        }

        /// <summary>Copies frame <paramref name="index"/> (0 = oldest) into <paramref name="destination"/> (FrameSize floats).</summary>
        public void ReadFrame(int index, Span<float> destination)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            new ReadOnlySpan<float>(_data, Physical(index) * FrameSize, FrameSize).CopyTo(destination);
        }

        /// <summary>Index of the last frame at or before <paramref name="time"/> (clamped to the recorded range).</summary>
        public int FrameIndexAt(float time)
        {
            if (Count == 0) return -1;
            if (time <= OldestTime) return 0;
            if (time >= NewestTime) return Count - 1;
            int lo = 0, hi = Count - 1;            // invariant: time(lo) <= time < time(hi)
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_times[Physical(mid)] <= time) lo = mid; else hi = mid;
            }
            return lo;
        }

        /// <summary>
        /// Restores <paramref name="sources"/> to simulated time <paramref name="time"/> (clamped to the recorded range).
        /// With <paramref name="interpolate"/> the states of the two surrounding frames are blended linearly; without, the
        /// frame at or before <paramref name="time"/> is restored exactly. Returns false if nothing is recorded or the
        /// systems no longer match the recorded layout.
        /// </summary>
        public bool Seek(IReadOnlyList<IReplayable> sources, float time, bool interpolate = true)
        {
            if (Count == 0 || sources == null || !LayoutMatches(sources)) return false;
            int i = FrameIndexAt(time);
            int a = Physical(i) * FrameSize;
            float t0 = _times[Physical(i)];
            if (interpolate && i < Count - 1 && time > t0)
            {
                int j = Physical(i + 1);
                float t1 = _times[j];
                float u = t1 > t0 ? System.Math.Clamp((time - t0) / (t1 - t0), 0f, 1f) : 0f;
                int b = j * FrameSize;
                for (int k = 0; k < FrameSize; k++) _scratch[k] = _data[a + k] + (_data[b + k] - _data[a + k]) * u;
                Restore(sources, _scratch, 0);
            }
            else
            {
                Restore(sources, _data, a);
            }
            return true;
        }

        void Restore(IReadOnlyList<IReplayable> sources, float[] buffer, int baseIndex)
        {
            for (int s = 0; s < sources.Count; s++)
                sources[s].ReadState(new ReadOnlySpan<float>(buffer, baseIndex + _offsets[s], _sizes[s]));
        }

        // ---------- markers ----------

        /// <summary>
        /// Adds a marker. Dropped if a marker of the same kind is within <see cref="MarkerMergeWindow"/> before it,
        /// or if it is older than the recorded range.
        /// </summary>
        public bool AddMarker(ReplayMarkerKind kind, float time, string label = null)
        {
            if (!float.IsFinite(time)) return false;
            if (Count > 0 && time < OldestTime) return false;
            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                var m = _markers[i];
                if (m.Time < time - MarkerMergeWindow) break;
                if (m.Kind == kind && MathF.Abs(m.Time - time) <= MarkerMergeWindow) return false;
            }
            var marker = new ReplayMarker(time, kind, label);
            int at = _markers.Count;
            while (at > 0 && _markers[at - 1].Time > time) at--;
            _markers.Insert(at, marker);
            return true;
        }

        /// <summary>Last marker strictly before <paramref name="time"/> (minus a small tolerance).</summary>
        public bool TryGetPreviousMarker(float time, out ReplayMarker marker, float tolerance = 1e-3f)
        {
            for (int i = _markers.Count - 1; i >= 0; i--)
                if (_markers[i].Time < time - tolerance) { marker = _markers[i]; return true; }
            marker = default;
            return false;
        }

        /// <summary>First marker strictly after <paramref name="time"/> (plus a small tolerance).</summary>
        public bool TryGetNextMarker(float time, out ReplayMarker marker, float tolerance = 1e-3f)
        {
            for (int i = 0; i < _markers.Count; i++)
                if (_markers[i].Time > time + tolerance) { marker = _markers[i]; return true; }
            marker = default;
            return false;
        }

        void PruneMarkers()
        {
            float oldest = OldestTime;
            int remove = 0;
            while (remove < _markers.Count && _markers[remove].Time < oldest) remove++;
            if (remove > 0) _markers.RemoveRange(0, remove);
        }
    }
}
