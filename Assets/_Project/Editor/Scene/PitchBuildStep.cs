using Fifini.Core.SetPieces;
using Fifini.Runtime.Stadium;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// B4 · 110: replaces the core placeholder ground with the pitch: a subdivided ground mesh (full 105 × 68 pitch
    /// plus run-off) using <c>Fifini/PitchGround</c>, whose markings come from <see cref="PitchGeometry"/>, and a
    /// surround floor out to the stands. Registers the new ground as <see cref="SceneKeys.Ground"/> (with a
    /// MeshCollider for placement ray casts).
    /// </summary>
    public sealed class PitchBuildStep : ISceneBuildStep
    {
        public int Order => 110;
        public string Name => "B4 Pitch (ground mesh, markings, stripes)";

        public const string MaterialPath = SceneAssets.PitchMaterials + "/PitchGround.mat";
        const float CellSize = 2f;

        public void Build(SceneBuildContext ctx)
        {
            if (ctx.TryGet(SceneKeys.Ground, out var placeholder) && placeholder != null)
                Object.DestroyImmediate(placeholder);

            var mat = SceneAssets.LoadOrCreateMaterial(MaterialPath, "Fifini/PitchGround", null);
            ApplyGeometry(mat);

            var rect = StadiumLayout.GroundRect;
            var mesh = BuildGrid(rect, CellSize);
            var ground = SceneAssets.MeshObject("Pitch Ground", ctx.Pitch, mesh, mat, ShadowCastingMode.Off);
            ground.AddComponent<MeshCollider>().sharedMesh = mesh;
            SceneAssets.MarkStatic(ground);
            ctx.Register(SceneKeys.Ground, ground);

            // Surround: floor between the run-off and the stands (and under them), slightly below the grass.
            var surroundMat = SceneAssets.LitMaterial("Surround", new Color(0.23f, 0.25f, 0.24f), 0f, 0.15f);
            float hw = StadiumLayout.HalfWidth;
            var outer = Rect.MinMaxRect(-hw - 120f, -120f, hw + 120f, StadiumLayout.PitchLength + 120f);
            var surround = SceneAssets.MeshObject("Surround Floor", ctx.Pitch, BuildGrid(outer, 30f, -0.02f), surroundMat,
                ShadowCastingMode.Off);
            SceneAssets.MarkStatic(surround);
        }

        /// <summary>Writes the regulation dimensions into the material (always, so it follows PitchGeometry).</summary>
        public static void ApplyGeometry(Material m)
        {
            SceneAssets.SetFloat(m, "_PitchHalfWidth", PitchGeometry.PitchWidth * 0.5f);
            SceneAssets.SetFloat(m, "_PitchLength", StadiumLayout.PitchLength);
            SceneAssets.SetFloat(m, "_LineWidth", PitchGeometry.LineWidth);
            SceneAssets.SetFloat(m, "_GoalHalfWidth", PitchGeometry.GoalWidth * 0.5f);
            SceneAssets.SetFloat(m, "_GoalAreaDepth", PitchGeometry.GoalAreaDepth);
            SceneAssets.SetFloat(m, "_GoalAreaHalfWidth", PitchGeometry.GoalAreaWidth * 0.5f);
            SceneAssets.SetFloat(m, "_PenaltyAreaDepth", PitchGeometry.PenaltyAreaDepth);
            SceneAssets.SetFloat(m, "_PenaltyAreaHalfWidth", PitchGeometry.PenaltyAreaWidth * 0.5f);
            SceneAssets.SetFloat(m, "_PenaltySpotDistance", PitchGeometry.PenaltySpotDistance);
            SceneAssets.SetFloat(m, "_PenaltyArcRadius", PitchGeometry.PenaltyArcRadius);
            SceneAssets.SetFloat(m, "_CornerArcRadius", PitchGeometry.CornerArcRadius);
            SceneAssets.SetFloat(m, "_CentreCircleRadius", StadiumLayout.CentreCircleRadius);
            SceneAssets.SetFloat(m, "_SpotRadius", StadiumLayout.PenaltySpotRadius);
            UnityEditor.EditorUtility.SetDirty(m);
        }

        /// <summary>Flat grid on XZ (normal +Y), UV = world XZ in metres.</summary>
        public static Mesh BuildGrid(Rect rect, float cell, float y = 0f)
        {
            int nx = Mathf.Max(1, Mathf.CeilToInt(rect.width / cell));
            int nz = Mathf.Max(1, Mathf.CeilToInt(rect.height / cell));
            var positions = new Vector3[(nx + 1) * (nz + 1)];
            var normals = new Vector3[positions.Length];
            var uvs = new Vector2[positions.Length];
            for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float x = Mathf.Lerp(rect.xMin, rect.xMax, i / (float)nx);
                float z = Mathf.Lerp(rect.yMin, rect.yMax, j / (float)nz);
                int k = j * (nx + 1) + i;
                positions[k] = new Vector3(x, y, z);
                normals[k] = Vector3.up;
                uvs[k] = new Vector2(x, z);
            }
            var tris = new int[nx * nz * 6];
            int t = 0;
            for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                // Clockwise seen from above (+Y) = front face in Unity.
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
            var mesh = new Mesh { name = "Ground Grid" };
            if (positions.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
