using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Time;
using Xunit;

namespace Fifini.Core.Tests
{
    /// <summary>Minimal replayable: a float array.</summary>
    sealed class FakeReplayable : IReplayable
    {
        public FakeReplayable(string id, int size) { ReplayId = id; Values = new float[size]; }
        public float[] Values;
        public string ReplayId { get; }
        public int StateSize => Values.Length;
        public void WriteState(Span<float> destination) => Values.AsSpan().CopyTo(destination);
        public void ReadState(ReadOnlySpan<float> source) => source.CopyTo(Values);
        public void Set(float v) { for (int i = 0; i < Values.Length; i++) Values[i] = v + i; }
    }

    public class ReplayRecorderTests
    {
        const float Dt = 1f / 60f;

        static (ReplayRecorder rec, FakeReplayable a, FakeReplayable b, List<IReplayable> list) Setup(int capacity = 100)
        {
            var a = new FakeReplayable("a", 3);
            var b = new FakeReplayable("b", 2);
            return (new ReplayRecorder(capacity, 0.25f), a, b, new List<IReplayable> { a, b });
        }

        [Fact]
        public void SeekRestoresEveryRecordedFrameExactly()
        {
            var (rec, a, b, list) = Setup();
            for (int f = 0; f < 50; f++)
            {
                a.Set(f); b.Set(100 + f);
                rec.Record(list, (f + 1) * Dt);
            }
            Assert.Equal(50, rec.Count);
            Assert.Equal(5, rec.FrameSize);
            for (int f = 0; f < 50; f++)
            {
                a.Set(-1); b.Set(-1);
                Assert.True(rec.Seek(list, (f + 1) * Dt, false));
                Assert.Equal(new float[] { f, f + 1, f + 2 }, a.Values);
                Assert.Equal(new float[] { 100 + f, 101 + f }, b.Values);
            }
        }

        [Fact]
        public void InterpolatedSeekBlendsTheTwoSurroundingFrames()
        {
            var (rec, a, _, list) = Setup();
            a.Set(0f); rec.Record(list, 1f);
            a.Set(10f); rec.Record(list, 2f);
            Assert.True(rec.Seek(list, 1.25f, true));
            Assert.Equal(2.5f, a.Values[0], 5);
            Assert.True(rec.Seek(list, 1.25f, false));
            Assert.Equal(0f, a.Values[0], 5);
        }

        [Fact]
        public void SeekClampsToTheRecordedRange()
        {
            var (rec, a, _, list) = Setup();
            for (int f = 0; f < 10; f++) { a.Set(f); rec.Record(list, f); }
            rec.Seek(list, -5f);
            Assert.Equal(0f, a.Values[0]);
            rec.Seek(list, 99f);
            Assert.Equal(9f, a.Values[0]);
        }

        [Fact]
        public void RingBufferKeepsTheNewestFrames()
        {
            var (rec, a, _, list) = Setup(capacity: 8);
            for (int f = 0; f < 20; f++) { a.Set(f); rec.Record(list, f); }
            Assert.Equal(8, rec.Count);
            Assert.Equal(12f, rec.OldestTime);
            Assert.Equal(19f, rec.NewestTime);
            for (int i = 0; i < rec.Count; i++) Assert.Equal(12f + i, rec.FrameTime(i));
            rec.Seek(list, 12f, false);
            Assert.Equal(12f, a.Values[0]);
            Assert.Equal(7, rec.FrameIndexAt(100f));
        }

        [Fact]
        public void ChangingTheSetOfSystemsRestartsTheRecording()
        {
            var (rec, a, b, list) = Setup();
            int changes = 0;
            rec.LayoutChanged += () => changes++;
            rec.Record(list, 0.1f);
            rec.Record(list, 0.2f);
            Assert.Equal(1, changes);
            var c = new FakeReplayable("c", 4);
            list.Add(c);
            Assert.False(rec.Seek(list, 0.1f), "old frames don't match the new layout");
            rec.Record(list, 0.3f);
            Assert.Equal(2, changes);
            Assert.Equal(1, rec.Count);
            Assert.Equal(9, rec.FrameSize);
        }

        [Fact]
        public void ARewindOfTheClockStartsANewRecording()
        {
            var (rec, a, _, list) = Setup();
            for (int f = 1; f <= 5; f++) rec.Record(list, f);
            rec.AddMarker(ReplayMarkerKind.Kick, 4f);
            rec.Record(list, 0.5f);
            Assert.Equal(1, rec.Count);
            Assert.Equal(0.5f, rec.OldestTime);
            Assert.Empty(rec.Markers);
        }

        [Fact]
        public void MarkersAreSortedMergedAndPrunedWithTheirFrames()
        {
            var (rec, a, _, list) = Setup(capacity: 10);
            for (int f = 0; f < 10; f++) rec.Record(list, f);
            Assert.True(rec.AddMarker(ReplayMarkerKind.Bounce, 5f));
            Assert.False(rec.AddMarker(ReplayMarkerKind.Bounce, 5.1f), "same kind inside the merge window");
            Assert.True(rec.AddMarker(ReplayMarkerKind.NetContact, 5.1f), "other kinds are kept");
            Assert.True(rec.AddMarker(ReplayMarkerKind.Kick, 2f, "free kick"));
            Assert.False(rec.AddMarker(ReplayMarkerKind.Kick, -3f), "older than the buffer");
            Assert.Equal(new[] { 2f, 5f, 5.1f }, new[] { rec.Markers[0].Time, rec.Markers[1].Time, rec.Markers[2].Time });

            Assert.True(rec.TryGetNextMarker(2f, out var next));
            Assert.Equal(5f, next.Time);
            Assert.True(rec.TryGetPreviousMarker(5f, out var prev));
            Assert.Equal(ReplayMarkerKind.Kick, prev.Kind);
            Assert.Equal("free kick", prev.Label);
            Assert.False(rec.TryGetNextMarker(6f, out _));

            for (int f = 10; f < 16; f++) rec.Record(list, f);   // oldest frame is now 6
            Assert.Empty(rec.Markers);
        }

        [Fact]
        public void BallFlightRoundTripsThroughTheRecorder()
        {
            var env = new PhysicsEnvironment();
            var ball = new BallSimulator(new BallParams(), env);
            ball.Place(new Vector3(0f, 0.11f, 20f));
            ball.Kick(new Vector3(1f, 8f, -22f), new Vector3(0f, 30f, 0f));
            var rec = new ReplayRecorder(600);
            var list = new List<IReplayable> { ball };
            var snapshots = new List<BallState>();
            float t = 0f;
            for (int i = 0; i < 240; i++)
            {
                ball.Step(1f / 120f, t);
                t += 1f / 120f;
                rec.Record(list, t);
                snapshots.Add(ball.State);
            }
            for (int i = 0; i < 240; i += 17)
            {
                rec.Seek(list, rec.FrameTime(i), false);
                Assert.Equal(snapshots[i].Position, ball.State.Position);
                Assert.Equal(snapshots[i].Velocity, ball.State.Velocity);
                Assert.Equal(snapshots[i].AngularVelocity, ball.State.AngularVelocity);
                Assert.Equal(snapshots[i].Orientation, ball.State.Orientation);
            }
        }

        [Fact]
        public void ReplayingAndResumingGivesTheSameFutureAsNeverReplaying()
        {
            // Determinism: restore the newest frame after scrubbing, then keep simulating.
            var envA = new PhysicsEnvironment();
            var envB = new PhysicsEnvironment();
            var a = new BallSimulator(new BallParams(), envA);
            var b = new BallSimulator(new BallParams(), envB);
            foreach (var s in new[] { a, b })
            {
                s.Place(new Vector3(0f, 0.11f, 20f));
                s.Kick(new Vector3(0f, 6f, -20f), new Vector3(0f, 20f, 0f));
            }
            var rec = new ReplayRecorder(300);
            var list = new List<IReplayable> { b };
            var playback = new ReplayPlayback(rec);
            float t = 0f;
            for (int i = 0; i < 120; i++) { a.Step(1f / 120f, t); b.Step(1f / 120f, t); t += 1f / 120f; rec.Record(list, t); }

            Assert.True(playback.Enter(list, 0.2f));
            playback.Advance(list, 0.3f);
            playback.StepFrames(list, -5);
            playback.Exit(list);

            for (int i = 0; i < 120; i++) { a.Step(1f / 120f, t); b.Step(1f / 120f, t); t += 1f / 120f; }
            Assert.Equal(a.State.Position, b.State.Position);
            Assert.Equal(a.State.Velocity, b.State.Velocity);
        }

        [Fact]
        public void ClothRoundTripsThroughTheRecorder()
        {
            var env = new PhysicsEnvironment();
            var cloth = ClothSystem.CreateGrid("flag", 6, 5, new Vector3(0f, 1.5f, 0f), new Vector3(0.5f, 0f, 0f),
                                               new Vector3(0f, -0.4f, 0f), ClothPresets.NylonFlag(), env);
            for (int j = 0; j < cloth.ResolutionY; j++) cloth.Pin(cloth.Index(0, j));
            var rec = new ReplayRecorder(64);
            var list = new List<IReplayable> { cloth };
            float t = 0f;
            for (int i = 0; i < 30; i++) { cloth.Step(1f / 120f, t); t += 1f / 120f; rec.Record(list, t); }
            var expected = (Vector3[])cloth.Positions.Clone();
            for (int i = 0; i < 30; i++) { cloth.Step(1f / 120f, t); t += 1f / 120f; }
            Assert.True(rec.Seek(list, rec.NewestTime, false));
            for (int k = 0; k < expected.Length; k++) Assert.Equal(expected[k], cloth.Positions[k]);
        }
    }
}
