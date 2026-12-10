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
        // ---------- Shell layers and fade ----------

        [Fact]
        public void LayerHeightsAreEvenlySpacedUpToOne()
        {
            Assert.Equal(0.125f, GrassLod.LayerHeight(0, 8), 5);
            Assert.Equal(1f, GrassLod.LayerHeight(7, 8), 5);
            Assert.Equal(1f, GrassLod.LayerHeight(99, 8), 5);      // clamped
            Assert.Equal(1f, GrassLod.LayerHeight(0, 0), 5);       // at least one layer
            for (int k = 1; k < 8; k++)
                Assert.True(GrassLod.LayerHeight(k, 8) > GrassLod.LayerHeight(k - 1, 8));
        }

        [Fact]
        public void DistanceFadeIsFullNearZeroFarAndMonotonic()
        {
            Assert.Equal(1f, GrassLod.DistanceFade(0f, 70f));
            Assert.Equal(1f, GrassLod.DistanceFade(70f * GrassLod.FadeStartFraction, 70f));
            Assert.Equal(0f, GrassLod.DistanceFade(70f, 70f));
            Assert.Equal(0f, GrassLod.DistanceFade(10f, 0f));
            Assert.Equal(0f, GrassLod.DistanceFade(10f, float.NaN));
            float previous = 1f;
            for (float d = 0f; d < 80f; d += 0.25f)
            {
                float f = GrassLod.DistanceFade(d, 70f);
                Assert.InRange(f, 0f, 1f);
                Assert.True(f <= previous + 1e-6f, $"not monotonic at {d}");
                previous = f;
            }
        }

        [Fact]
        public void QualityProfilesScaleTheBudget()
        {
            var high = GrassQualityProfile.For(SimQuality.High);
            var low = GrassQualityProfile.For(SimQuality.Low);
            Assert.InRange(high.ValidShellCount, 6, 10);           // the game preset: a few layers
            Assert.True(low.ValidShellCount < high.ValidShellCount);
            Assert.True(low.StrandsPerSquareMetre < high.StrandsPerSquareMetre);
            Assert.True(low.ShellFadeDistance < high.ShellFadeDistance);
            Assert.Equal(1, new GrassQualityProfile { ShellCount = -3 }.ValidShellCount);
            Assert.Equal(16, new GrassQualityProfile { ShellCount = 99 }.ValidShellCount);
            Assert.Equal(1600f, high.StrandsPerSquareMetre, 3);
        }

        // ---------- Layout ----------

        [Fact]
        public void LayoutCoversThePenaltyAreaAndTheGoal()
        {
            var layout = new GrassLayout(2f);
            float halfBox = PitchGeometry.PenaltyAreaWidth / 2f;
            Assert.True(layout.Contains(halfBox, PitchGeometry.PenaltyAreaDepth));
            Assert.True(layout.Contains(-halfBox, 0f));
            Assert.True(layout.Contains(0f, -PitchGeometry.GoalDepthBottom), "grass under the net");
            Assert.True(layout.Contains(0f, 30f), "free kicks up to 30 m out");
            Assert.False(layout.Contains(PitchGeometry.CornerPositiveX.X, 0f), "corners are plain ground");
            Assert.True(layout.CellsX * layout.CellSize >= layout.SizeX - 1e-3f);
            Assert.True(layout.CellsZ * layout.CellSize >= layout.SizeZ - 1e-3f);
            var uv = layout.ToUv(layout.MaxX, layout.MinZ);
            Assert.Equal(1f, uv.X, 5);
            Assert.Equal(0f, uv.Y, 5);
        }

        [Fact]
        public void EdgesFadeOutAndTheBoxIsFull()
        {
            var layout = new GrassLayout(2f);
            Assert.Equal(1f, layout.EdgeFactor(0f, 11f));
            Assert.Equal(1f, layout.EdgeFactor(PitchGeometry.PenaltyAreaWidth / 2f, PitchGeometry.PenaltyAreaDepth));
            Assert.Equal(1f, layout.EdgeFactor(0f, 0f), 5);        // goal line fully covered
            Assert.Equal(0f, layout.EdgeFactor(layout.MaxX, 10f));
            Assert.Equal(0f, layout.EdgeFactor(0f, layout.MaxZ + 1f));
            float mid = layout.EdgeFactor(layout.MaxX - GrassLayout.EdgeFadeWidth / 2f, 10f);
            Assert.InRange(mid, 0.4f, 0.6f);
        }

        [Fact]
        public void ShellMeshHasOneGridPerLayerTopFirst()
        {
            var layout = new GrassLayout(2f);
            layout.BuildShellMesh(8, out var positions, out var uvs, out var indices);
            Assert.Equal(8 * layout.VerticesPerLayer, positions.Length);
            Assert.Equal(positions.Length, uvs.Length);
            Assert.Equal(8 * layout.IndicesPerLayer, indices.Length);
            Assert.True(positions.Length < 65536, "16-bit index buffer");
            Assert.Equal(1f, uvs[0].X, 5);                                   // top layer first
            Assert.Equal(0.125f, uvs[positions.Length - 1].X, 5);           // bottom layer last
            foreach (int i in indices) Assert.InRange(i, 0, positions.Length - 1);
            foreach (var p in positions)
            {
                Assert.Equal(0f, p.Y);
                Assert.True(layout.Contains(p.X, p.Z));
            }
            // Same winding as the pitch ground grid: Unity normal cross(b − a, c − a) points up (+Y).
            var a = positions[indices[0]]; var b = positions[indices[1]]; var c = positions[indices[2]];
            Assert.True(Vector3.Cross(b - a, c - a).Y > 0f);
            // Edge vertices carry no grass, inner ones full grass.
            Assert.Equal(0f, uvs[0].Y);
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
        public void ShellOffsetGrowsQuadraticallyWithLayerHeight()
        {
            var tip = new Vector2(0.5f, -0.2f);
            Assert.Equal(Vector2.Zero, GrassBending.ShellOffset(tip, 0f, 0.05f));
            var top = GrassBending.ShellOffset(tip, 1f, 0.05f);
            Assert.Equal(0.025f, top.X, 6);
            Assert.Equal(-0.01f, top.Y, 6);
            var half = GrassBending.ShellOffset(tip, 0.5f, 0.05f);
            Assert.Equal(top.X * 0.25f, half.X, 6);
            Assert.Equal(top, GrassBending.ShellOffset(tip, 3f, 0.05f));    // h clamped to 1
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
