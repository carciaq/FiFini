using System;
using System.Numerics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Grass
{
    /// <summary>
    /// The grass-covered rectangle (the modelled pitch area plus a run-off margin) and its chunk grid.
    /// Chunks are the unit of CPU frustum culling; blades inside a chunk are generated on the GPU.
    /// </summary>
    public sealed class GrassLayout
    {
        /// <summary>Run-off beside the touchlines, m.</summary>
        public const float SideMargin = 2f;

        /// <summary>Run-off behind the goal line, m.</summary>
        public const float BehindGoalMargin = 3f;

        public GrassLayout(float chunkSize = 4f)
        {
            ChunkSize = MathF.Max(0.5f, chunkSize);
            MinX = -PitchGeometry.PitchWidth / 2f - SideMargin;
            MaxX = PitchGeometry.PitchWidth / 2f + SideMargin;
            MinZ = -BehindGoalMargin;
            MaxZ = PitchGeometry.ModelledLength;
            ChunksX = (int)MathF.Ceiling((MaxX - MinX) / ChunkSize);
            ChunksZ = (int)MathF.Ceiling((MaxZ - MinZ) / ChunkSize);
        }

        public float ChunkSize { get; }
        public float MinX { get; }
        public float MaxX { get; }
        public float MinZ { get; }
        public float MaxZ { get; }
        public float SizeX => MaxX - MinX;
        public float SizeZ => MaxZ - MinZ;
        public int ChunksX { get; }
        public int ChunksZ { get; }
        public int ChunkCount => ChunksX * ChunksZ;
        public Vector3 Center => new Vector3((MinX + MaxX) / 2f, 0f, (MinZ + MaxZ) / 2f);

        public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;

        /// <summary>Lower corner (x, z) of chunk (cx, cz). The last row/column may stick out of the area: blades
        /// outside <see cref="Contains"/> are discarded on the GPU.</summary>
        public Vector2 ChunkMin(int cx, int cz) => new Vector2(MinX + cx * ChunkSize, MinZ + cz * ChunkSize);

        /// <summary>Distance from <paramref name="point"/> to the closest point of the chunk's box
        /// (height 0..<paramref name="height"/>).</summary>
        public float DistanceToChunk(int cx, int cz, Vector3 point, float height = 0.2f)
        {
            Vector2 min = ChunkMin(cx, cz);
            float x = MathF.Max(min.X, MathF.Min(point.X, min.X + ChunkSize));
            float z = MathF.Max(min.Y, MathF.Min(point.Z, min.Y + ChunkSize));
            float y = MathF.Max(0f, MathF.Min(point.Y, height));
            return Vector3.Distance(point, new Vector3(x, y, z));
        }

        /// <summary>Texture coordinates (0..1) of a world point in maps that cover the area (trample map).</summary>
        public Vector2 ToUv(float x, float z) => new Vector2((x - MinX) / SizeX, (z - MinZ) / SizeZ);
    }
}
