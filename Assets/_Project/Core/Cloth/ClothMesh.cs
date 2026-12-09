using System;
using System.Collections.Generic;
using System.Numerics;

namespace Fifini.Core.Cloth
{
    /// <summary>
    /// Topology and rest shape of a cloth that is not a single rectangular grid (e.g. the goal net: back + roof +
    /// two sides welded together). Produced by <see cref="ClothMeshBuilder"/>, consumed by
    /// <see cref="ClothSystem(string, ClothMesh, ClothSettings, Physics.PhysicsEnvironment)"/>.
    /// </summary>
    public sealed class ClothMesh
    {
        /// <summary>Rest positions (world space, m).</summary>
        public Vector3[] Positions;

        /// <summary>Texture coordinates per particle (same length as <see cref="Positions"/>), may be null.</summary>
        public Vector2[] UVs;

        /// <summary>3 indices per triangle.</summary>
        public int[] Triangles;

        public List<Spring> Springs = new List<Spring>();

        /// <summary>Grid dimensions if the mesh is one rectangular grid; otherwise (ParticleCount, 1).</summary>
        public int ResolutionX, ResolutionY;

        public int ParticleCount => Positions?.Length ?? 0;
    }

    /// <summary>
    /// Builds cloth meshes out of quadrilateral panels (bilinear patches). Vertices of different panels that land
    /// on the same point are welded, so panels sharing an edge become one continuous cloth. Springs: structural
    /// (grid neighbours), shear (both diagonals) and bend (skip-one) inside each panel; duplicates along shared
    /// edges are removed. No bend springs cross a seam, so seams behave like soft creases (the corners of a net).
    /// </summary>
    public sealed class ClothMeshBuilder
    {
        /// <summary>Two vertices closer than this (m) are welded into one particle.</summary>
        public float WeldDistance = 1e-3f;

        readonly List<Vector3> _positions = new List<Vector3>();
        readonly List<Vector2> _uvs = new List<Vector2>();
        readonly List<int> _triangles = new List<int>();
        readonly List<Spring> _springs = new List<Spring>();
        readonly HashSet<long> _springKeys = new HashSet<long>();
        readonly Dictionary<long, List<int>> _cells = new Dictionary<long, List<int>>();
        readonly List<int[,]> _panels = new List<int[,]>();

        public int ParticleCount => _positions.Count;

        /// <summary>
        /// Adds a bilinear panel with corners p00 (u=0,v=0), p10 (u=1,v=0), p01 (u=0,v=1), p11 (u=1,v=1) sampled with
        /// resU × resV particles. Triangles wind so their normal is cross(dv, du) (flip with <paramref name="flip"/>).
        /// UVs are the panel's local coordinates in metres plus <paramref name="uvOffset"/>.
        /// Returns the panel id for <see cref="PanelIndex"/>.
        /// </summary>
        public int AddQuadPanel(Vector3 p00, Vector3 p10, Vector3 p01, Vector3 p11, int resU, int resV,
                                bool flip = false, Vector2 uvOffset = default)
        {
            if (resU < 2 || resV < 2) throw new ArgumentException("A panel needs at least 2×2 particles.");
            var idx = new int[resU, resV];
            float lenU = 0.5f * (Vector3.Distance(p00, p10) + Vector3.Distance(p01, p11));
            float lenV = 0.5f * (Vector3.Distance(p00, p01) + Vector3.Distance(p10, p11));
            for (int j = 0; j < resV; j++)
                for (int i = 0; i < resU; i++)
                {
                    float u = i / (float)(resU - 1), v = j / (float)(resV - 1);
                    Vector3 p = Vector3.Lerp(Vector3.Lerp(p00, p10, u), Vector3.Lerp(p01, p11, u), v);
                    idx[i, j] = AddVertex(p, uvOffset + new Vector2(u * lenU, v * lenV));
                }

            for (int j = 0; j < resV - 1; j++)
                for (int i = 0; i < resU - 1; i++)
                {
                    int a = idx[i, j], b = idx[i + 1, j], c = idx[i, j + 1], d = idx[i + 1, j + 1];
                    if (((i + j) & 1) == 0) { Tri(a, c, b, flip); Tri(b, c, d, flip); }
                    else { Tri(a, c, d, flip); Tri(a, d, b, flip); }
                }

            for (int j = 0; j < resV; j++)
                for (int i = 0; i < resU; i++)
                {
                    int p = idx[i, j];
                    if (i + 1 < resU) AddSpring(p, idx[i + 1, j], SpringType.Structural);
                    if (j + 1 < resV) AddSpring(p, idx[i, j + 1], SpringType.Structural);
                    if (i + 1 < resU && j + 1 < resV)
                    {
                        AddSpring(p, idx[i + 1, j + 1], SpringType.Shear);
                        AddSpring(idx[i + 1, j], idx[i, j + 1], SpringType.Shear);
                    }
                    if (i + 2 < resU) AddSpring(p, idx[i + 2, j], SpringType.Bend);
                    if (j + 2 < resV) AddSpring(p, idx[i, j + 2], SpringType.Bend);
                }

            _panels.Add(idx);
            return _panels.Count - 1;
        }

        /// <summary>Particle index of sample (i, j) of a panel.</summary>
        public int PanelIndex(int panel, int i, int j) => _panels[panel][i, j];

        public int PanelResolutionU(int panel) => _panels[panel].GetLength(0);
        public int PanelResolutionV(int panel) => _panels[panel].GetLength(1);

        public ClothMesh Build()
        {
            return new ClothMesh
            {
                Positions = _positions.ToArray(),
                UVs = _uvs.ToArray(),
                Triangles = _triangles.ToArray(),
                Springs = new List<Spring>(_springs),
                ResolutionX = _positions.Count,
                ResolutionY = 1,
            };
        }

        /// <summary>Number of samples needed so that cells are at most <paramref name="cellSize"/> long.</summary>
        public static int SamplesFor(float length, float cellSize) =>
            System.Math.Max(2, (int)MathF.Ceiling(length / MathF.Max(1e-3f, cellSize) - 1e-3f) + 1);

        int AddVertex(Vector3 p, Vector2 uv)
        {
            float w = MathF.Max(1e-6f, WeldDistance);
            int cx = (int)MathF.Floor(p.X / w), cy = (int)MathF.Floor(p.Y / w), cz = (int)MathF.Floor(p.Z / w);
            float w2 = w * w;
            for (int dz = -1; dz <= 1; dz++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (_cells.TryGetValue(CellKey(cx + dx, cy + dy, cz + dz), out var list))
                            foreach (int k in list)
                                if (Vector3.DistanceSquared(_positions[k], p) <= w2) return k;

            int index = _positions.Count;
            _positions.Add(p);
            _uvs.Add(uv);
            long key = CellKey(cx, cy, cz);
            if (!_cells.TryGetValue(key, out var cell)) _cells[key] = cell = new List<int>(1);
            cell.Add(index);
            return index;
        }

        static long CellKey(int x, int y, int z) =>
            ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        void Tri(int a, int b, int c, bool flip)
        {
            if (a == b || b == c || a == c) return; // degenerate after welding
            _triangles.Add(a);
            if (flip) { _triangles.Add(c); _triangles.Add(b); }
            else { _triangles.Add(b); _triangles.Add(c); }
        }

        void AddSpring(int a, int b, SpringType type)
        {
            if (a == b) return;
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (!_springKeys.Add(key)) return;
            float rest = Vector3.Distance(_positions[a], _positions[b]);
            if (rest < 1e-6f) return;
            _springs.Add(new Spring(a, b, rest, type));
        }
    }
}
