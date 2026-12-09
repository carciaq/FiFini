using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>Small helper to assemble flat-shaded procedural meshes (positions, normals, uv, colours).</summary>
    public sealed class SceneMeshBuilder
    {
        readonly List<Vector3> _positions = new List<Vector3>();
        readonly List<Vector3> _normals = new List<Vector3>();
        readonly List<Vector2> _uvs = new List<Vector2>();
        readonly List<Color> _colors = new List<Color>();
        readonly List<int> _triangles = new List<int>();

        public int VertexCount => _positions.Count;

        public int AddVertex(Vector3 p, Vector3 n, Vector2 uv, Color c)
        {
            _positions.Add(p);
            _normals.Add(n);
            _uvs.Add(uv);
            _colors.Add(c);
            return _positions.Count - 1;
        }

        /// <summary>Adds triangle (a, b, c), flipping its winding if needed so its front face points along
        /// <paramref name="facing"/> (Unity: front face normal = cross(b − a, c − a)).</summary>
        public void AddTriangle(int a, int b, int c, Vector3 facing)
        {
            Vector3 n = Vector3.Cross(_positions[b] - _positions[a], _positions[c] - _positions[a]);
            if (Vector3.Dot(n, facing) < 0f) { int t = b; b = c; c = t; }
            _triangles.Add(a);
            _triangles.Add(b);
            _triangles.Add(c);
        }

        /// <summary>Quad a-b-c-d (in order around the edge) with one flat normal.</summary>
        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color,
            Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
        {
            normal = normal.normalized;
            int ia = AddVertex(a, normal, uvA, color);
            int ib = AddVertex(b, normal, uvB, color);
            int ic = AddVertex(c, normal, uvC, color);
            int id = AddVertex(d, normal, uvD, color);
            AddTriangle(ia, ib, ic, normal);
            AddTriangle(ia, ic, id, normal);
        }

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color)
        {
            AddQuad(a, b, c, d, normal, color, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
        }

        /// <summary>Axis-aligned box in the builder's space (all six faces).</summary>
        public void AddBox(Vector3 min, Vector3 max, Color color)
        {
            Vector3 p000 = new Vector3(min.x, min.y, min.z), p100 = new Vector3(max.x, min.y, min.z);
            Vector3 p010 = new Vector3(min.x, max.y, min.z), p110 = new Vector3(max.x, max.y, min.z);
            Vector3 p001 = new Vector3(min.x, min.y, max.z), p101 = new Vector3(max.x, min.y, max.z);
            Vector3 p011 = new Vector3(min.x, max.y, max.z), p111 = new Vector3(max.x, max.y, max.z);
            AddQuad(p010, p110, p111, p011, Vector3.up, color);
            AddQuad(p000, p100, p101, p001, Vector3.down, color);
            AddQuad(p000, p100, p110, p010, Vector3.back, color);
            AddQuad(p001, p101, p111, p011, Vector3.forward, color);
            AddQuad(p000, p001, p011, p010, Vector3.left, color);
            AddQuad(p100, p101, p111, p110, Vector3.right, color);
        }

        /// <summary>Convex/star-shaped polygon fan around vertex 0 with a flat normal.</summary>
        public void AddFan(IList<Vector3> polygon, Vector3 normal, Color color)
        {
            if (polygon.Count < 3) return;
            normal = normal.normalized;
            int first = VertexCount;
            for (int i = 0; i < polygon.Count; i++) AddVertex(polygon[i], normal, Vector2.zero, color);
            for (int i = 1; i < polygon.Count - 1; i++)
            {
                Vector3 n = Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
                if (n.sqrMagnitude < 1e-10f) continue; // skip degenerate (collinear) triangles
                AddTriangle(first, first + i, first + i + 1, normal);
            }
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            if (_positions.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(_positions);
            mesh.SetNormals(_normals);
            mesh.SetUVs(0, _uvs);
            mesh.SetColors(_colors);
            mesh.SetTriangles(_triangles, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
