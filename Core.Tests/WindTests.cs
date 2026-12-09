using System.Numerics;
using Fifini.Core.Math;
using Fifini.Core.Wind;
using Xunit;

namespace Fifini.Core.Tests
{
    public class WindTests
    {
        [Fact]
        public void NoiseIsDeterministicAndBounded()
        {
            for (int i = 0; i < 2000; i++)
            {
                var p = new Vector3(i * 0.37f, i * 0.11f - 40f, i * -0.23f);
                float a = Noise.Gradient(p), b = Noise.Gradient(p);
                Assert.Equal(a, b);
                Assert.InRange(a, -1.5f, 1.5f);
            }
        }

        [Fact]
        public void NoiseIsZeroOnLatticeAndContinuous()
        {
            Assert.Equal(0f, Noise.Gradient(3, -2, 7), 5);
            float a = Noise.Gradient(1.5f, 2.5f, 3.5f), b = Noise.Gradient(1.5001f, 2.5f, 3.5f);
            Assert.True(System.MathF.Abs(a - b) < 0.01f);
        }

        [Fact]
        public void SteadyWindBlowsAlongHeadingAtSpeed()
        {
            var s = new WindSettings { Speed = 5f, DirectionDegrees = 90f, Turbulence = 0f };
            var w = new NoiseWindField(s).Sample(new Vector3(3, 1, 8), 2f);
            Assert.Equal(5f, w.X, 3);
            Assert.Equal(0f, w.Z, 3);
            Assert.Equal(0f, w.Y, 3);
        }

        [Fact]
        public void TurbulentWindVariesInSpaceAndTimeButAveragesNearMeanDirection()
        {
            var s = new WindSettings { Speed = 6f, DirectionDegrees = 0f, Turbulence = 0.8f };
            var f = new NoiseWindField(s);
            Vector3 sum = Vector3.Zero; float min = float.MaxValue, max = 0f;
            for (int i = 0; i < 400; i++)
            {
                var v = f.Sample(new Vector3(i * 1.3f, 0.5f, i * 0.7f), i * 0.05f);
                sum += v; min = System.MathF.Min(min, v.Length()); max = System.MathF.Max(max, v.Length());
            }
            Assert.True(max - min > 2f, "gusts should change wind strength");
            Vector3 mean = sum / 400f;
            Assert.True(mean.Z > 3f && System.MathF.Abs(mean.X) < 2f);
        }
    }
}
