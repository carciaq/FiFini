using System;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// The rectangle covered by shell grass: the end of the pitch the game camera looks at (penalty area plus a
    /// margin, from behind the goal to <see cref="PitchGeometry.ModelledLength"/>). Everywhere else only the pitch
    /// ground (stripes + lines) is drawn. The shells fade out over <see cref="EdgeFadeWidth"/> at every edge so the
    /// border never shows, and are built as one grid mesh with <see cref="BuildShellMesh"/>.
    /// </summary>
    public sealed class GrassLayout
    {
        /// <summary>Extra width beside the penalty area, m (each side).</summary>
        public const float SideMargin = 6f;

        /// <summary>Grass behind the goal line, m (the net reaches 2 m back).</summary>
        public const float BehindGoalMargin = 4f;

        /// <summary>Width of the fade band at the edges of the area, m.</summary>
        public const float EdgeFadeWidth = 3f;

        public GrassLayout(float cellSize = 2f)
        {
            CellSize = float.IsFinite(cellSize) ? MathF.Max(0.5f, cellSize) : 2f;
            MaxX = PitchGeometry.PenaltyAreaWidth / 2f + SideMargin;
            MinX = -MaxX;
            MinZ = -BehindGoalMargin;
            MaxZ = PitchGeometry.ModelledLength;
            CellsX = (int)MathF.Ceiling((MaxX - MinX) / CellSize - 1e-4f);
            CellsZ = (int)MathF.Ceiling((MaxZ - MinZ) / CellSize - 1e-4f);
        }

        public float CellSize { get; }
        public float MinX { get; }
        public float MaxX { get; }
        public float MinZ { get; }
        public float MaxZ { get; }
        public float SizeX => MaxX - MinX;
        public float SizeZ => MaxZ - MinZ;
        public int CellsX { get; }
        public int CellsZ { get; }
        public Vector3 Center => new Vector3((MinX + MaxX) / 2f, 0f, (MinZ + MaxZ) / 2f);

        /// <summary>Vertices of one shell layer: (CellsX + 1) · (CellsZ + 1).</summary>
        public int VerticesPerLayer => (CellsX + 1) * (CellsZ + 1);

        /// <summary>Triangle-list indices of one shell layer: CellsX · CellsZ · 6.</summary>
        public int IndicesPerLayer => CellsX * CellsZ * 6;

        public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;

        /// <summary>Texture coordinates (0..1) of a world point over the area.</summary>
        public Vector2 ToUv(float x, float z) => new Vector2((x - MinX) / SizeX, (z - MinZ) / SizeZ);

        /// <summary>Shell coverage multiplier at (x, z): 1 inside, smoothly 0 at the edges, 0 outside.</summary>
        public float EdgeFactor(float x, float z)
        {
            float d = MathF.Min(MathF.Min(x - MinX, MaxX - x), MathF.Min(z - MinZ, MaxZ - z));
            if (d <= 0f) return 0f;
            float t = MathF.Min(1f, d / EdgeFadeWidth);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// One mesh with <paramref name="layers"/> flat grids over the area at y = 0 (the shader lifts each layer).
        /// uv.x = layer height h (0..1], uv.y = <see cref="EdgeFactor"/>. Layers are written top first, so the GPU
        /// draws the upper shells before the lower ones they hide. Triangles are clockwise seen from +Y.
        /// </summary>
        public void BuildShellMesh(int layers, out Vector3[] positions, out Vector2[] uvs, out int[] indices)
        {
            layers = System.Math.Max(1, layers);
            int perLayer = VerticesPerLayer;
            positions = new Vector3[perLayer * layers];
            uvs = new Vector2[positions.Length];
            indices = new int[IndicesPerLayer * layers];
            int v = 0, t = 0;
            for (int n = 0; n < layers; n++)
            {
                float h = GrassLod.LayerHeight(layers - 1 - n, layers);   // top layer first
                int baseIndex = v;
                for (int j = 0; j <= CellsZ; j++)
                for (int i = 0; i <= CellsX; i++)
                {
                    float x = MathF.Min(MaxX, MinX + i * CellSize);
                    float z = MathF.Min(MaxZ, MinZ + j * CellSize);
                    positions[v] = new Vector3(x, 0f, z);
                    uvs[v] = new Vector2(h, EdgeFactor(x, z));
                    v++;
                }
                for (int j = 0; j < CellsZ; j++)
                for (int i = 0; i < CellsX; i++)
                {
                    int a = baseIndex + j * (CellsX + 1) + i, b = a + 1, c = a + CellsX + 1, d = c + 1;
                    indices[t++] = a; indices[t++] = c; indices[t++] = b;
                    indices[t++] = b; indices[t++] = c; indices[t++] = d;
                }
            }
        }
    }
}
