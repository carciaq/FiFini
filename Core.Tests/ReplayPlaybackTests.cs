using System.Collections.Generic;
using Fifini.Core.Time;
using Xunit;

namespace Fifini.Core.Tests
{
    public class ReplayPlaybackTests
    {
        static (ReplayPlayback playback, FakeReplayable a, List<IReplayable> list) Recorded(int frames = 121, float dt = 0.01f)
        {
            var a = new FakeReplayable("a", 1);
            var list = new List<IReplayable> { a };
            var rec = new ReplayRecorder(1000);
            for (int f = 0; f < frames; f++)
            {
                a.Values[0] = f;          // value = frame index, time = f · dt
                rec.Record(list, f * dt);
            }
            return (new ReplayPlayback(rec), a, list);
        }

        [Fact]
        public void EnterRequiresARecording()
        {
            var a = new FakeReplayable("a", 1);
            var playback = new ReplayPlayback(new ReplayRecorder(10));
            Assert.False(playback.Enter(new List<IReplayable> { a }));
            Assert.False(playback.Active);
        }

        [Fact]
        public void PlaysAtTheRequestedTimeScale()
        {
            var (playback, a, list) = Recorded(frames: 121, dt: 1f / 64f);   // exact binary times
            playback.Interpolate = false;
            Assert.True(playback.Enter(list, 0f));
            playback.Speed = 0.25f;
            for (int i = 0; i < 8; i++) playback.Advance(list, 0.125f);       // 1 real second
            Assert.Equal(0.25f, playback.Cursor);
            Assert.Equal(16f, a.Values[0]);                                   // 0.25 s / (1/64 s)
            Assert.True(playback.Playing);
        }

        [Fact]
        public void SpeedIsClamped()
        {
            var (playback, _, _) = Recorded();
            playback.Speed = 100f;
            Assert.Equal(ReplayPlayback.MaxSpeed, playback.Speed);
            playback.Speed = 0f;
            Assert.Equal(ReplayPlayback.MinSpeed, playback.Speed);
            playback.Speed = float.NaN;
            Assert.Equal(ReplayPlayback.MinSpeed, playback.Speed);
        }

        [Fact]
        public void StopsAtTheEndOrLoops()
        {
            var (playback, a, list) = Recorded();
            playback.Enter(list, 1.1f);
            playback.Speed = 1f;
            playback.Advance(list, 0.5f);
            Assert.False(playback.Playing);
            Assert.Equal(1.2f, playback.Cursor, 4);
            Assert.Equal(120f, a.Values[0], 3);

            playback.Loop = true;
            playback.Playing = true;
            playback.SeekTo(list, 1.1f);
            playback.Advance(list, 0.2f);                         // 1.3 → wraps to 0.1
            Assert.True(playback.Playing);
            Assert.Equal(0.1f, playback.Cursor, 3);
        }

        [Fact]
        public void StepsWholeFramesAndSnapsBackFromBetweenFrames()
        {
            var (playback, a, list) = Recorded();
            playback.Enter(list, 0.5f, play: false);
            Assert.True(playback.StepFrames(list, 1));
            Assert.Equal(51f, a.Values[0]);
            Assert.True(playback.StepFrames(list, -3));
            Assert.Equal(48f, a.Values[0]);

            playback.SeekTo(list, 0.555f);                        // between frames 55 and 56 (interpolated)
            Assert.Equal(55.5f, a.Values[0], 3);
            playback.StepFrames(list, -1);
            Assert.Equal(55f, a.Values[0]);
            Assert.False(playback.Playing);
        }

        [Fact]
        public void JumpsBetweenMarkers()
        {
            var (playback, _, list) = Recorded();
            playback.Recorder.AddMarker(ReplayMarkerKind.Kick, 0.2f);
            playback.Recorder.AddMarker(ReplayMarkerKind.NetContact, 0.9f);
            playback.Enter(list, 0.5f);
            Assert.True(playback.JumpToNextMarker(list));
            Assert.Equal(0.9f, playback.Cursor, 4);
            Assert.False(playback.Playing);
            Assert.True(playback.JumpToPreviousMarker(list));
            Assert.Equal(0.2f, playback.Cursor, 4);
            Assert.False(playback.JumpToPreviousMarker(list));
        }

        [Fact]
        public void ExitRestoresTheNewestFrameExactly()
        {
            var (playback, a, list) = Recorded();
            playback.Enter(list, 0.3f);
            playback.Advance(list, 0.05f);
            playback.Exit(list);
            Assert.False(playback.Active);
            Assert.Equal(120f, a.Values[0]);
            Assert.Equal(1.2f, playback.Cursor, 4);
        }

        [Fact]
        public void NormalizedSeekCoversTheRange()
        {
            var (playback, a, list) = Recorded();
            playback.Enter(list, 0f, play: false);
            playback.SeekNormalized(list, 0.5f);
            Assert.Equal(0.6f, playback.Cursor, 4);
            Assert.Equal(0.5f, playback.Normalized, 4);
            Assert.Equal(60f, a.Values[0], 3);
        }
    }
}
