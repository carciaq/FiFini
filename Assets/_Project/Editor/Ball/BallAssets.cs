using System.Collections.Generic;
using Fifini.Core.Ball;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools
{
    /// <summary>
    /// Generates the procedural ball assets in Assets/_Project/Rendering/Ball:
    /// <list type="bullet">
    /// <item><c>BallMesh.asset</c>: unit-radius truncated icosahedron (12 pentagons + 20 hexagons) projected to the
    /// sphere with grooved seams (<see cref="BallMeshData"/>). Submesh 0 = hexagons, 1 = pentagons. Vertex colour =
    /// panel colour darkened in the seam; UV0 = panel-local coordinates; UV1 = (seam 0..1, 1 for pentagons).</item>
    /// <item><c>BallPanels.mat</c> / <c>BallAccent.mat</c>: URP Lit materials for the two submeshes (fictional design,
    /// white panels with deep-teal pentagons). Existing materials are kept so hand tweaks survive; one that lost its
    /// shader (e.g. the removed demo shader <c>Fifini/Shaded</c>) is switched back to URP Lit.</item>
    /// </list>
    /// Menu: FiFini ▸ Ball ▸ Generate Ball Mesh.
    /// </summary>
    public static class BallAssets
    {
        public const string Folder = "Assets/_Project/Rendering/Ball";
        public const string MeshPath = Folder + "/BallMesh.asset";
        public const string PanelMaterialPath = Folder + "/BallPanels.mat";
        public const string AccentMaterialPath = Folder + "/BallAccent.mat";

        static readonly Color PanelColor = new Color(0.94f, 0.94f, 0.92f);
        static readonly Color AccentColor = new Color(0.05f, 0.33f, 0.36f);

        [MenuItem("FiFini/Ball/Generate Ball Mesh", priority = 300)]
        public static void GenerateFromMenu()
        {
            var mesh = EnsureMesh(true);
            EnsureMaterials();
            AssetDatabase.SaveAssets();
            Debug.Log($"[FiFini] Ball mesh generated: {mesh.vertexCount} vertices, {mesh.subMeshCount} submeshes → {MeshPath}");
            Selection.activeObject = mesh;
        }

        /// <summary>Loads the ball mesh, creating it if missing (or rebuilding it in place when
        /// <paramref name="regenerate"/>, which keeps its GUID and therefore every reference).</summary>
        public static Mesh EnsureMesh(bool regenerate)
        {
            EnsureFolder();
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (mesh != null && !regenerate) return mesh;

            bool create = mesh == null;
            if (create) mesh = new Mesh();
            Fill(mesh, BallMeshData.Build(1f, 7, 0.012f, 0.08f));
            if (create) AssetDatabase.CreateAsset(mesh, MeshPath);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        /// <summary>[hexagon panels, pentagon accents] — the submesh order of the ball mesh.</summary>
        public static Material[] EnsureMaterials()
        {
            EnsureFolder();
            return new[]
            {
                EnsureMaterial(PanelMaterialPath, PanelColor, 0.62f),
                EnsureMaterial(AccentMaterialPath, AccentColor, 0.55f),
            };
        }

        static void Fill(Mesh mesh, BallMeshData data)
        {
            int n = data.Vertices.Count;
            var vertices = new List<Vector3>(n);
            var normals = new List<Vector3>(n);
            var uv0 = new List<Vector2>(n);
            var uv1 = new List<Vector2>(n);
            var colors = new List<Color>(n);
            for (int i = 0; i < n; i++)
            {
                var v = data.Vertices[i];
                var nr = data.Normals[i];
                vertices.Add(new Vector3(v.X, v.Y, v.Z));
                normals.Add(new Vector3(nr.X, nr.Y, nr.Z));
                uv0.Add(new Vector2(data.Uv[i].X, data.Uv[i].Y));
                bool pentagon = data.PanelIndex[i] < 12;
                float seam = data.Seam[i];
                uv1.Add(new Vector2(seam, pentagon ? 1f : 0f));
                Color baseColor = pentagon ? AccentColor : PanelColor;
                colors.Add(Color.Lerp(baseColor, baseColor * 0.35f, seam));
            }

            mesh.Clear();
            mesh.name = "FiFini Ball (truncated icosahedron)";
            mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(data.HexagonTriangles, 0, false);
            mesh.SetTriangles(data.PentagonTriangles, 1, false);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
        }

        static Material EnsureMaterial(string path, Color color, float smoothness)
        {
            var shader = Shader.Find(UrpLitShaderName);
            if (shader == null) shader = Shader.Find("Standard");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null)
            {
                if (NeedsUrpLit(mat) && shader != null)
                {
                    mat.shader = shader;
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                    EditorUtility.SetDirty(mat);
                }
                return mat;
            }
            mat = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            else mat.color = color;
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        const string UrpLitShaderName = "Universal Render Pipeline/Lit";

        /// <summary>The material's shader is gone (error shader) or is a removed FiFini demo shader.</summary>
        static bool NeedsUrpLit(Material mat)
        {
            var s = mat.shader;
            if (s == null) return true;
            return s.name == "Hidden/InternalErrorShader" || s.name.StartsWith("Fifini/Shaded", System.StringComparison.Ordinal);
        }

        static void EnsureFolder()
        {
            if (AssetDatabase.IsValidFolder(Folder)) return;
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Rendering"))
                AssetDatabase.CreateFolder("Assets/_Project", "Rendering");
            AssetDatabase.CreateFolder("Assets/_Project/Rendering", "Ball");
        }
    }
}
