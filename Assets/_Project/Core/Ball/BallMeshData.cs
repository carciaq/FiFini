using System;
using System.Collections.Generic;
using System.Numerics;

namespace Fifini.Core.Ball
{
    /// <summary>
    /// The classic 32-panel ball pattern: a truncated icosahedron (12 pentagons + 20 hexagons, 60 corners,
    /// 90 edges). Built by cutting every icosahedron edge at 1/3 and 2/3: each icosahedron vertex becomes a
    /// pentagon, each face a hexagon. Corners and centres are returned on the unit sphere.
    /// </summary>
    public static class TruncatedIcosahedron
    {
        public sealed class Panel
        {
            /// <summary>Unit vector through the panel centre.</summary>
            public Vector3 Center;
            /// <summary>Corners on the unit sphere, in cyclic order.</summary>
            public Vector3[] Corners;
            public bool IsPentagon => Corners.Length == 5;
        }

        public static Vector3[] IcosahedronVertices()
        {
            float phi = (1f + MathF.Sqrt(5f)) / 2f;
            var v = new List<Vector3>(12);
            foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -phi, phi })
            {
                v.Add(new Vector3(0f, a, b));
                v.Add(new Vector3(a, b, 0f));
                v.Add(new Vector3(b, 0f, a));
            }
            return v.ToArray();
        }

        /// <summary>12 pentagons first, then 20 hexagons.</summary>
        public static List<Panel> Panels()
        {
            var ico = IcosahedronVertices();
            float edge2 = 4f; // squared edge length of this icosahedron (edge = 2)
            bool Adjacent(int i, int j) => i != j && MathF.Abs(Vector3.DistanceSquared(ico[i], ico[j]) - edge2) < 1e-3f;

            var panels = new List<Panel>(32);
            for (int i = 0; i < ico.Length; i++)
            {
                var corners = new List<Vector3>(5);
                for (int j = 0; j < ico.Length; j++)
                    if (Adjacent(i, j)) corners.Add(Vector3.Lerp(ico[i], ico[j], 1f / 3f));
                Vector3 axis = Vector3.Normalize(ico[i]);
                panels.Add(new Panel { Center = axis, Corners = SortAround(axis, corners) });
            }

            for (int a = 0; a < ico.Length; a++)
            for (int b = a + 1; b < ico.Length; b++)
            for (int c = b + 1; c < ico.Length; c++)
            {
                if (!Adjacent(a, b) || !Adjacent(b, c) || !Adjacent(a, c)) continue;
                Vector3 A = ico[a], B = ico[b], C = ico[c];
                var corners = new[]
                {
                    Vector3.Lerp(A, B, 1f / 3f), Vector3.Lerp(A, B, 2f / 3f),
                    Vector3.Lerp(B, C, 1f / 3f), Vector3.Lerp(B, C, 2f / 3f),
                    Vector3.Lerp(C, A, 1f / 3f), Vector3.Lerp(C, A, 2f / 3f),
                };
                for (int k = 0; k < corners.Length; k++) corners[k] = Vector3.Normalize(corners[k]);
                panels.Add(new Panel { Center = Vector3.Normalize(A + B + C), Corners = corners });
            }
            return panels;
        }

        static Vector3[] SortAround(Vector3 axis, List<Vector3> points)
        {
            Vector3 u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            Vector3 w = Vector3.Cross(axis, u);
            var sorted = new List<Vector3>(points);
            sorted.Sort((p, q) => MathF.Atan2(Vector3.Dot(p, w), Vector3.Dot(p, u))
                                       .CompareTo(MathF.Atan2(Vector3.Dot(q, w), Vector3.Dot(q, u))));
            for (int k = 0; k < sorted.Count; k++) sorted[k] = Vector3.Normalize(sorted[k]);
            return sorted.ToArray();
        }
    }

    /// <summary>
    /// Engine-independent triangle mesh of a panelled ball: every panel of the truncated icosahedron is
    /// subdivided into concentric rings, projected to the sphere, and sunk into a groove along its border (the
    /// stitched seam). Panels do not share vertices, so the groove gets a crisp V profile. Triangles are wound so
    /// that cross(b − a, c − a) points outward (Unity's front-face convention). The Editor converts this to a
    /// <c>UnityEngine.Mesh</c>; submesh 0 = hexagons, submesh 1 = pentagons.
    /// </summary>
    public sealed class BallMeshData
    {
        public readonly List<Vector3> Vertices = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        /// <summary>Panel-local planar coordinates in 0..1 (for decals / leather detail).</summary>
        public readonly List<Vector2> Uv = new List<Vector2>();
        /// <summary>0 in the panel, rising to 1 at the bottom of the seam groove.</summary>
        public readonly List<float> Seam = new List<float>();
        /// <summary>Index of the panel (0–11 pentagons, 12–31 hexagons) of each vertex.</summary>
        public readonly List<int> PanelIndex = new List<int>();
        public readonly List<int> HexagonTriangles = new List<int>();
        public readonly List<int> PentagonTriangles = new List<int>();

        public float Radius { get; private set; }

        /// <param name="radius">Sphere radius, m (1 → unit ball, scaled by the renderer).</param>
        /// <param name="edgeSegments">Subdivisions per panel edge (smoothness of the silhouette).</param>
        /// <param name="grooveDepth">Seam depth as a fraction of the radius.</param>
        /// <param name="grooveWidth">Seam half-width as a fraction of the panel's centre-to-edge distance.</param>
        public static BallMeshData Build(float radius = 1f, int edgeSegments = 6, float grooveDepth = 0.012f,
                                         float grooveWidth = 0.08f)
        {
            edgeSegments = System.Math.Max(1, edgeSegments);
            grooveWidth = System.Math.Clamp(grooveWidth, 0.01f, 0.4f);
            var data = new BallMeshData { Radius = radius };

            // Ring fractions from the centre (0) to the panel border (1); the last three shape the groove.
            float g = grooveWidth;
            var rings = new List<float> { 0f };
            int inner = System.Math.Max(2, edgeSegments / 2 + 1);
            for (int i = 1; i <= inner; i++) rings.Add((1f - g) * i / inner);
            rings.Add(1f - g * 0.4f);
            rings.Add(1f);

            var panels = TruncatedIcosahedron.Panels();
            for (int p = 0; p < panels.Count; p++)
                data.AddPanel(p, panels[p], rings, edgeSegments, radius, grooveDepth, g);
            return data;
        }

        void AddPanel(int panelIndex, TruncatedIcosahedron.Panel panel, List<float> rings, int segments,
                      float radius, float depth, float grooveWidth)
        {
            int m = panel.Corners.Length;
            int loop = m * segments;
            var border = new Vector3[loop];
            for (int i = 0; i < m; i++)
            {
                Vector3 a = panel.Corners[i], b = panel.Corners[(i + 1) % m];
                for (int j = 0; j < segments; j++) border[i * segments + j] = Vector3.Lerp(a, b, j / (float)segments);
            }

            // Tangent frame for the panel UVs.
            Vector3 c = panel.Center;
            Vector3 u = Vector3.Normalize(panel.Corners[0] - c * Vector3.Dot(panel.Corners[0], c));
            Vector3 w = Vector3.Cross(c, u);
            float extent = 0f;
            foreach (var corner in panel.Corners) extent = MathF.Max(extent, (corner - c * Vector3.Dot(corner, c)).Length());

            int first = Vertices.Count;
            for (int r = 0; r < rings.Count; r++)
            {
                float f = rings[r];
                float seam = SmoothStep(1f - grooveWidth, 1f, f);
                float scale = radius * (1f - depth * seam);
                int count = r == 0 ? 1 : loop;
                for (int l = 0; l < count; l++)
                {
                    Vector3 dir = Vector3.Normalize(Vector3.Lerp(c, border[l], f));
                    Vertices.Add(dir * scale);
                    Normals.Add(Vector3.Zero);
                    Seam.Add(seam);
                    PanelIndex.Add(panelIndex);
                    Vector3 planar = dir / MathF.Max(1e-6f, Vector3.Dot(dir, c)) - c;
                    Uv.Add(new Vector2(0.5f + 0.5f * Vector3.Dot(planar, u) / extent,
                                       0.5f + 0.5f * Vector3.Dot(planar, w) / extent));
                }
            }

            var tris = panel.IsPentagon ? PentagonTriangles : HexagonTriangles;
            int RingStart(int r) => first + (r == 0 ? 0 : 1 + (r - 1) * loop);
            for (int l = 0; l < loop; l++)
                AddTriangle(tris, first, RingStart(1) + l, RingStart(1) + (l + 1) % loop);
            for (int r = 1; r < rings.Count - 1; r++)
            {
                int a0 = RingStart(r), b0 = RingStart(r + 1);
                for (int l = 0; l < loop; l++)
                {
                    int l1 = (l + 1) % loop;
                    AddTriangle(tris, a0 + l, b0 + l, b0 + l1);
                    AddTriangle(tris, a0 + l, b0 + l1, a0 + l1);
                }
            }

            // Area-weighted vertex normals within the panel (gives the groove its sloped walls).
            int vEnd = Vertices.Count;
            for (int t = 0; t < tris.Count; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                if (i0 < first || i0 >= vEnd) continue;
                Vector3 nrm = Vector3.Cross(Vertices[i1] - Vertices[i0], Vertices[i2] - Vertices[i0]);
                Normals[i0] += nrm; Normals[i1] += nrm; Normals[i2] += nrm;
            }
            for (int i = first; i < vEnd; i++)
                Normals[i] = Normals[i].LengthSquared() > 1e-20f ? Vector3.Normalize(Normals[i]) : Vector3.Normalize(Vertices[i]);
        }

        void AddTriangle(List<int> tris, int a, int b, int c)
        {
            Vector3 nrm = Vector3.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]);
            if (Vector3.Dot(nrm, Vertices[a] + Vertices[b] + Vertices[c]) < 0f) (b, c) = (c, b);
            tris.Add(a); tris.Add(b); tris.Add(c);
        }

        static float SmoothStep(float e0, float e1, float x)
        {
            float t = System.Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
