using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Shading
{
    /// <summary>
    /// Builds the mesh drawn by the barycentric wireframe: every triangle of the source (all triangle submeshes) gets
    /// three vertices of its own, with barycentric coordinates (1,0,0), (0,1,0), (0,0,1) in UV channel 2 (TEXCOORD2).
    /// The <c>Fifini/Wireframe</c> shader draws a line where the smallest coordinate approaches 0, i.e. on the edges —
    /// the classic alternative to a geometry shader, which URP and Metal don't support.
    /// </summary>
    public static class BarycentricMesh
    {
        /// <summary>UV channel holding the barycentric coordinates (TEXCOORD2 in the shader).</summary>
        public const int Channel = 2;

        static readonly List<Vector3> SourceVertices = new List<Vector3>(4096);
        static readonly List<int> SourceTriangles = new List<int>(12288);
        static readonly List<Vector3> Positions = new List<Vector3>(12288);
        static readonly List<Vector3> Barycentrics = new List<Vector3>(12288);
        static readonly List<int> Indices = new List<int>(12288);

        static readonly Vector3 CornerA = new Vector3(1f, 0f, 0f);
        static readonly Vector3 CornerB = new Vector3(0f, 1f, 0f);
        static readonly Vector3 CornerC = new Vector3(0f, 0f, 1f);

        /// <summary>Number of triangles in the triangle submeshes of <paramref name="mesh"/>.</summary>
        public static int TriangleCount(Mesh mesh)
        {
            if (mesh == null) return 0;
            long indices = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
                if (mesh.GetTopology(s) == MeshTopology.Triangles) indices += mesh.GetIndexCount(s);
            return (int)(indices / 3);
        }

        /// <summary>
        /// Fills <paramref name="target"/> from <paramref name="source"/> (which must be readable). Returns false if the
        /// source can't be read or has no triangles; the target is then left empty.
        /// </summary>
        public static bool Build(Mesh source, Mesh target)
        {
            if (target == null) return false;
            target.Clear();
            if (source == null || !source.isReadable) return false;

            SourceVertices.Clear();
            source.GetVertices(SourceVertices);
            Positions.Clear();
            Barycentrics.Clear();
            Indices.Clear();

            for (int s = 0; s < source.subMeshCount; s++)
            {
                if (source.GetTopology(s) != MeshTopology.Triangles) continue;
                SourceTriangles.Clear();
                source.GetTriangles(SourceTriangles, s);
                for (int t = 0; t + 2 < SourceTriangles.Count; t += 3)
                {
                    int i0 = SourceTriangles[t], i1 = SourceTriangles[t + 1], i2 = SourceTriangles[t + 2];
                    if (i0 >= SourceVertices.Count || i1 >= SourceVertices.Count || i2 >= SourceVertices.Count) continue;
                    int b = Positions.Count;
                    Positions.Add(SourceVertices[i0]);
                    Positions.Add(SourceVertices[i1]);
                    Positions.Add(SourceVertices[i2]);
                    Barycentrics.Add(CornerA);
                    Barycentrics.Add(CornerB);
                    Barycentrics.Add(CornerC);
                    Indices.Add(b);
                    Indices.Add(b + 1);
                    Indices.Add(b + 2);
                }
            }
            if (Positions.Count == 0) return false;

            target.indexFormat = Positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            target.SetVertices(Positions);
            target.SetUVs(Channel, Barycentrics);
            target.SetIndices(Indices, MeshTopology.Triangles, 0, false);
            target.bounds = source.bounds;
            return true;
        }
    }
}
