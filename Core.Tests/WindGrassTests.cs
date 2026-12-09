using System.Numerics;
using Fifini.Core.Grass;
using Fifini.Core.SetPieces;
using Fifini.Core.Settings;
using Fifini.Core.Wind;
using Xunit;

namespace Fifini.Core.Tests
{
    public class WindGrassTests
    {
        // ---------- LOD ----------

        [Fact]
        public void DensityFactorIsFullNearZeroFarAndMonotonic()
        {
            Assert.Equal(1f, GrassLod.DensityFactor(0f, 12f, 35f));
            Assert.Equal(1f, GrassLod.DensityFactor(12f, 12f, 35f));
            Assert.Equal(0f, GrassLod.DensityFactor(35f, 12f, 35f));
            Assert.Equal(0f, GrassLod.DensityFactor(100f, 12f, 35f));
            float previous = 1f;
            for (float d = 0f; d < 40f; d += 0.1f)
            {
                float f = GrassLod.DensityFactor(d, 12f, 35f);
                Assert.InRange(f, 0f, 1f);
                Assert.True(f <= previous + 1e-6f, $"not monotonic at {d}");
                previous = f;
            }
        }

        [Fact]
        public void ThinningIsStableAndKeepsTheExpectedFraction()
        {
            const int n = 1000;
            int kept = 0;
            for (int i = 0; i < n; i++) if (GrassLod.Keep(i, n, 0.3f)) kept++;
            Assert.InRange(kept, 299, 301);
            // A blade kept at a lower density is also kept at any higher density (no popping order changes).
            for (int i = 0; i < n; i++)
                if (GrassLod.Keep(i, n, 0.3f)) Assert.True(GrassLod.Keep(i, n, 0.6f));
            Assert.Equal(1f, GrassLod.GrowIn(0, n, 1f));
            Assert.InRange(GrassLod.GrowIn(299, n, 0.3f), 0f, 0.05f);
        }

        [Fact]
        public void ThinnedBladesGetWiderButBounded()
        {
            Assert.Equal(1f, GrassLod.WidthCompensation(1f), 5);
            Assert.Equal(2f, GrassLod.WidthCompensation(0.25f), 4);
            Assert.Equal(GrassLod.MaxWidthCompensation, GrassLod.WidthCompensation(0.001f));
        }

        [Fact]
        public void BladeTopologyMatchesSegments()
        {
            Assert.Equal(21, GrassLod.VerticesPerBlade(4));
            Assert.Equal(15, GrassLod.VerticesPerBlade(3));
            Assert.Equal(9600, GrassLod.CandidatesPerChunk(600f, 4f));
        }

        [Fact]
        public void QualityProfilesScaleTheBudget()
        {
            var settings = new SimSettings();
            var high = GrassQualityProfile.For(QualityLevel.High);
            var low = GrassQualityProfile.For(QualityLevel.Low);
            Assert.Equal(settings.GrassDensity, high.EffectiveDensity(settings.GrassDensity));
            Assert.True(low.EffectiveDensity(settings.GrassDensity) < high.EffectiveDensity(settings.GrassDensity));
            Assert.True(low.BladeFarDistance < high.BladeFarDistance);
            Assert.True(low.MaxBlades < high.MaxBlades);
            Assert.InRange(high.BladeSegments, 3, 4);
            Assert.InRange(low.BladeSegments, 3, 4);
            Assert.True(high.ShellStartDistance < high.BladeFarDistance, "shells must overlap the blade band");
            Assert.True(high.ShellEndDistance > high.BladeFarDistance);
            Assert.Equal(0f, high.EffectiveDensity(-5f));
        }

        // ---------- Layout ----------

        [Fact]
        public void LayoutCoversTheModelledPitchWithChunks()
        {
            var layout = new GrassLayout(4f);
            Assert.True(layout.Contains(PitchGeometry.CornerPositiveX.X, 0f));
            Assert.True(layout.Contains(PitchGeometry.CornerNegativeX.X, PitchGeometry.ModelledLength));
            Assert.True(layout.Contains(0f, -1f), "run-off behind the goal line");
            Assert.True(layout.ChunksX * layout.ChunkSize >= layout.SizeX);
            Assert.True(layout.ChunksZ * layout.ChunkSize >= layout.SizeZ);
            Assert.Equal(layout.ChunksX * layout.ChunksZ, layout.ChunkCount);
            var uv = layout.ToUv(layout.MaxX, layout.MinZ);
            Assert.Equal(1f, uv.X, 5);
            Assert.Equal(0f, uv.Y, 5);
        }

        [Fact]
        public void ChunkDistanceIsZeroInsideAndGrowsOutside()
        {
            var layout = new GrassLayout(4f);
            var min = layout.ChunkMin(3, 2);
            Assert.Equal(0f, layout.DistanceToChunk(3, 2, new Vector3(min.X + 1f, 0.1f, min.Y + 1f)), 5);
            Assert.Equal(10f, layout.DistanceToChunk(3, 2, new Vector3(min.X + 1f, 10.2f, min.Y + 1f), 0.2f), 4);
        }

        // ---------- Bending ----------

        [Fact]
        public void NoWindNoBend()
        {
            Assert.Equal(Vector2.Zero, GrassBending.TipOffset(Vector3.Zero, Vector3.Zero, 1f));
        }

        [Fact]
        public void BendFollowsWindGrowsWithSpeedAndSaturates()
        {
            float previous = 0f;
            for (float v = 0.5f; v < 20f; v += 0.5f)
            {
                var w = new Vector3(v, 0f, 0f);
                var b = GrassBending.TipOffset(w, w, 1f);
                Assert.True(b.X > previous, $"bend must grow with speed (v = {v})");
                Assert.Equal(0f, b.Y, 5);
                Assert.True(b.X < GrassBending.MaxBend);
                previous = b.X;
            }
            Assert.True(previous > 0.8f * GrassBending.MaxBend, "strong wind nearly flattens the blade");
            // Gentle breeze bends a little: under 30 % of the height at 4 m/s.
            var breeze = new Vector3(0f, 0f, 4f);
            Assert.InRange(GrassBending.TipOffset(breeze, breeze, 1f).Length(), 0.05f, 0.3f);
        }

        [Fact]
        public void StifferBladesBendLess()
        {
            var w = new Vector3(3f, 0f, 5f);
            Assert.True(GrassBending.TipOffset(w, w, 1.3f).Length() < GrassBending.TipOffset(w, w, 0.7f).Length());
        }

        [Fact]
        public void DroppingGustOvershootsTowardRest()
        {
            // Gust was strong a moment ago, now weaker: the effective drive is lower than the current wind alone
            // (spring-like swing back), and a rising gust is anticipated with extra bend.
            var now = new Vector3(4f, 0f, 0f);
            float steady = GrassBending.TipOffset(now, now, 1f).X;
            float falling = GrassBending.TipOffset(now, new Vector3(8f, 0f, 0f), 1f).X;
            float rising = GrassBending.TipOffset(now, new Vector3(1f, 0f, 0f), 1f).X;
            Assert.True(falling < steady);
            Assert.True(rising > steady);
        }

        [Fact]
        public void TrampleOverridesWindAndTotalIsClamped()
        {
            var wind = new Vector2(0.5f, 0f);
            var flat = GrassBending.Combine(wind, new Vector2(0f, 1f), 1f);
            Assert.True(flat.Length() <= GrassBending.MaxTotalBend + 1e-5f);
            Assert.True(flat.Y > 0.8f, "flattened blades lie along the trample direction");
            Assert.Equal(wind, GrassBending.Combine(wind, Vector2.Zero, 0f));
            Assert.True(GrassBending.TipHeight(flat) < 0.5f);
            Assert.Equal(1f, GrassBending.TipHeight(Vector2.Zero), 5);
        }

        // ---------- Trample ----------

        [Fact]
        public void BallOnTheGroundFlattensUnderItAndPushesForward()
        {
            var ball = new Vector3(5f, 0.11f, 11f);
            Assert.True(TrampleModel.Stamp(new Vector2(5f, 11f), ball, 0.11f, new Vector2(3f, 0f), 0.07f, out var dir, out var a));
            Assert.Equal(1f, a, 4);
            Assert.True(dir.X > 0.99f, "under the ball the blades go along the rolling direction");

            Assert.True(TrampleModel.Stamp(new Vector2(5f, 11.06f), ball, 0.11f, Vector2.Zero, 0.07f, out dir, out a));
            Assert.True(a > 0f && a < 1f);
            Assert.True(dir.Y > 0.99f, "at rest the blades are pushed radially outward");

            Assert.False(TrampleModel.Stamp(new Vector2(5.5f, 11f), ball, 0.11f, Vector2.Zero, 0.07f, out _, out _));
        }

        [Fact]
        public void AirborneBallLeavesNoMark()
        {
            Assert.False(TrampleModel.Stamp(new Vector2(0f, 0f), new Vector3(0f, 0.5f, 0f), 0.11f, Vector2.Zero, 0.07f, out _, out _));
            // Grazing the tips flattens partially.
            Assert.True(TrampleModel.Stamp(new Vector2(0f, 0f), new Vector3(0f, 0.15f, 0f), 0.11f, Vector2.Zero, 0.07f, out _, out var a));
            Assert.InRange(a, 0.3f, 0.6f);
        }

        [Fact]
        public void GrassRecoversExponentially()
        {
            float tau = TrampleModel.DefaultRecoveryTime;
            Assert.Equal(1f, TrampleModel.RecoveryFactor(0f, tau));
            Assert.Equal(System.MathF.Exp(-1f), TrampleModel.RecoveryFactor(tau, tau), 5);
            // Stepping in small increments equals one big step (frame-rate independent).
            float a = 1f;
            for (int i = 0; i < 120; i++) a *= TrampleModel.RecoveryFactor(1f / 120f, tau);
            Assert.Equal(TrampleModel.RecoveryFactor(1f, tau), a, 4);
            Assert.Equal(0f, TrampleModel.RecoveryFactor(1f, 0f));
        }

        [Fact]
        public void StampKeepsTheFlatterValue()
        {
            var v = new Vector3(0f, 0.5f, 0.5f);
            Assert.Equal(v, TrampleModel.Apply(v, new Vector2(1f, 0f), 0.3f));
            Assert.Equal(new Vector3(0.8f, 0f, 0.8f), TrampleModel.Apply(v, new Vector2(1f, 0f), 0.8f));
        }

        // ---------- Wind (extra checks used by the grass) ----------

        [Fact]
        public void GustsTravelDownwind()
        {
            // With pure advection (no evolution) the field at x + d·speed·adv·t at time t equals the field at x at 0.
            var s = new WindSettings { Speed = 5f, DirectionDegrees = 90f, Turbulence = 0.7f, Evolution = 0f };
            var f = new NoiseWindField(s);
            var p = new Vector3(3f, 0.05f, 9f);
            float t = 2f;
            var shifted = p + new Vector3(1f, 0f, 0f) * (s.Speed * s.GustAdvection * t);
            var a = f.Sample(p, 0f);
            var b = f.Sample(shifted, t);
            Assert.Equal(a.X, b.X, 3);
            Assert.Equal(a.Z, b.Z, 3);
        }

        [Fact]
        public void ZeroSpeedMeansNoWind()
        {
            var f = new NoiseWindField(new WindSettings { Speed = 0f, Turbulence = 1f });
            Assert.Equal(Vector3.Zero, f.Sample(new Vector3(1f, 2f, 3f), 4f));
        }
    }
}
