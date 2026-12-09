using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Ball;
using Xunit;

namespace Fifini.Core.Tests
{
    public class BallMeshTests
    {
        [Fact]
        public void TruncatedIcosahedronHas12PentagonsAnd20Hexagons()
        {
            var panels = TruncatedIcosahedron.Panels();
            Assert.Equal(32, panels.Count);
            Assert.Equal(12, panels.FindAll(p => p.IsPentagon).Count);
            Assert.Equal(20, panels.FindAll(p => p.Corners.Length == 6).Count);

            // 60 distinct corners, all on the unit sphere, each shared by 3 panels
            var corners = new List<Vector3>();
            var uses = new List<int>();
            foreach (var p in panels)
            foreach (var c in p.Corners)
            {
                Assert.Equal(1f, c.Length(), 4);
                int i = corners.FindIndex(q => Vector3.Distance(q, c) < 1e-4f);
                if (i < 0) { corners.Add(c); uses.Add(1); } else uses[i]++;
            }
            Assert.Equal(60, corners.Count);
            Assert.All(uses, u => Assert.Equal(3, u));

            // all edges have the same (chord) length → 90 edges
            float edge = Vector3.Distance(panels[0].Corners[0], panels[0].Corners[1]);
            int edges = 0;
            foreach (var p in panels)
                for (int k = 0; k < p.Corners.Length; k++)
                {
                    Assert.Equal(edge, Vector3.Distance(p.Corners[k], p.Corners[(k + 1) % p.Corners.Length]), 3);
                    edges++;
                }
            Assert.Equal(180, edges); // every edge counted by its two panels
        }

        [Fact]
        public void BallMeshIsClosedOutwardAndGrooved()
        {
            const float depth = 0.012f;
            var m = BallMeshData.Build(1f, 6, depth);
            Assert.True(m.Vertices.Count < 65535);
            Assert.Equal(m.Vertices.Count, m.Normals.Count);
            Assert.Equal(m.Vertices.Count, m.Uv.Count);
            Assert.Equal(m.Vertices.Count, m.Seam.Count);
            Assert.True(m.PentagonTriangles.Count > 0 && m.HexagonTriangles.Count > 0);

            float minR = float.MaxValue, maxR = 0f;
            foreach (var v in m.Vertices) { minR = MathF.Min(minR, v.Length()); maxR = MathF.Max(maxR, v.Length()); }
            Assert.InRange(maxR, 0.999f, 1.0001f);
            Assert.InRange(minR, 1f - depth - 1e-4f, 1f - depth + 1e-4f);

            // Every triangle faces outward with Unity's winding: cross(b − a, c − a) · centroid > 0.
            double area = 0;
            foreach (var tris in new[] { m.PentagonTriangles, m.HexagonTriangles })
                for (int t = 0; t < tris.Count; t += 3)
                {
                    Vector3 a = m.Vertices[tris[t]], b = m.Vertices[tris[t + 1]], c = m.Vertices[tris[t + 2]];
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    Assert.True(Vector3.Dot(n, a + b + c) > 0f);
                    area += n.Length() / 2f;
                }
            Assert.InRange(area, 4 * System.Math.PI * 0.97, 4 * System.Math.PI * 1.03); // ≈ sphere area (+ groove walls), no holes or overlaps

            // Seam factor: 0 at panel centres, 1 on the borders. Normals unit length.
            Assert.Contains(m.Seam, s => s == 0f);
            Assert.Contains(m.Seam, s => s == 1f);
            Assert.All(m.Normals, n => Assert.Equal(1f, n.Length(), 3));
        }
    }
}
