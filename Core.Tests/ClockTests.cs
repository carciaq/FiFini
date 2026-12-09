using Fifini.Core.Time;
using Xunit;

namespace Fifini.Core.Tests
{
    public class ClockTests
    {
        sealed class Counter : ISimulated
        {
            public int Steps; public float LastTime;
            public void Step(float dt, float time) { Steps++; LastTime = time; }
        }

        [Fact]
        public void TakesFixedStepsAndKeepsRemainder()
        {
            var clock = new SimClock(0.01f);
            var c = new Counter();
            clock.Register(c);
            clock.Advance(0.035f);
            Assert.Equal(3, c.Steps);
            Assert.InRange(clock.Alpha, 0.45f, 0.55f);
        }

        [Fact]
        public void SlowMotionScalesSimulatedTime()
        {
            var clock = new SimClock(0.01f, 1000) { TimeScale = 0.25f };
            var c = new Counter();
            clock.Register(c);
            for (int i = 0; i < 100; i++) clock.Advance(0.01f); // 1 real second
            Assert.InRange(clock.Time, 0.24f, 0.26f);
        }

        [Fact]
        public void PausedDoesNothing()
        {
            var clock = new SimClock(0.01f) { Paused = true };
            var c = new Counter();
            clock.Register(c);
            clock.Advance(1f);
            Assert.Equal(0, c.Steps);
        }

        [Fact]
        public void CapsStepsAfterHitch()
        {
            var clock = new SimClock(0.01f, 8);
            var c = new Counter();
            clock.Register(c);
            Assert.Equal(8, clock.Advance(5f));
            Assert.Equal(0, clock.Advance(0.001f));
        }
    }
}
