using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// Draws the simulated shirt: a dynamic copy of the shirt mesh (same UVs and triangles, so the kit texture and
    /// its seams are kept) whose vertices come from the cloth particles every frame (vertices on a UV seam share one
    /// particle). Normals come from the cloth. Use a material with culling off (the inside shows at the collar and hem).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PlayerShirtRenderer : MonoBehaviour
    {
        [SerializeField] PlayerShirtCloth source;

        Mesh _mesh;
        Fifini.Core.Cloth.ClothSystem _cloth;
        Vector3[] _vertices, _normals;
        int[] _particleOf;

        public PlayerShirtCloth Source
        {
            get => source;
            set { Unhook(); source = value; Hook(); }
        }

        void OnEnable()
        {
            if (source == null) source = GetComponent<PlayerShirtCloth>();
            Hook();
        }

        void OnDisable() => Unhook();

        void OnDestroy()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
        }

        void Hook()
        {
            if (source == null) return;
            source.ClothCreated += Build;
            if (source.Cloth != null) Build(source.Cloth);
        }

        void Unhook()
        {
            if (source != null) source.ClothCreated -= Build;
        }

        void Build(Fifini.Core.Cloth.ClothSystem cloth)
        {
            _cloth = cloth;
            var src = source != null ? source.SourceMesh : null;
            var topology = source != null ? source.Topology : null;
            if (cloth == null || src == null || topology == null) return;
            if (_mesh == null)
            {
                _mesh = new Mesh { name = "Shirt (simulated)", hideFlags = HideFlags.DontSave };
                _mesh.MarkDynamic();
            }
            _mesh.Clear();
            int n = src.vertexCount;
            _mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _particleOf = topology.ParticleOfVertex;
            _vertices = new Vector3[n];
            _normals = new Vector3[n];
            Write();
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.uv = src.uv;
            _mesh.triangles = src.triangles;
            _mesh.RecalculateBounds();
            _mesh.RecalculateTangents();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        void LateUpdate()
        {
            if (source == null || _mesh == null) return;
            if (source.Cloth != _cloth) { Build(source.Cloth); return; }
            if (_cloth == null) return;
            Write();
            _mesh.SetVertices(_vertices);
            _mesh.SetNormals(_normals);
            _mesh.RecalculateBounds();
        }

        void Write()
        {
            var pos = _cloth.Positions;
            var nrm = _cloth.Normals;
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            for (int v = 0; v < _vertices.Length; v++)
            {
                int k = _particleOf[v];
                _vertices[v] = toLocal.MultiplyPoint3x4(new Vector3(pos[k].X, pos[k].Y, pos[k].Z));
                Vector3 q = toLocal.MultiplyVector(new Vector3(nrm[k].X, nrm[k].Y, nrm[k].Z));
                _normals[v] = q.sqrMagnitude > 1e-12f ? q.normalized : Vector3.up;
            }
        }
    }
}
