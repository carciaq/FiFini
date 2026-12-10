using Fifini.Core.Cloth;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Cloth
{
    /// <summary>
    /// Writes a <see cref="ClothComponent"/>'s particles into a dynamic <see cref="Mesh"/> every frame.
    /// The mesh is double-sided by geometry: every particle has a front and a back vertex (opposite normals,
    /// reversed triangles), so it lights correctly from both sides with any shader, including URP Lit with back-face
    /// culling. Vertices are written in the local space of this transform. The mesh is re-uploaded only when the cloth's
    /// <see cref="ClothSystem.StateVersion"/> or this transform changed (a sleeping net costs nothing per frame).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ClothMeshRenderer : MonoBehaviour
    {
        [SerializeField] ClothComponent source;

        [Tooltip("Texture repeats per metre of cloth (UV = cloth metres × this). Flag: 1/size to stretch the texture once.")]
        [SerializeField] Vector2 uvPerMetre = Vector2.one;

        [Tooltip("Back faces get their own vertices with flipped normals.")]
        [SerializeField] bool doubleSided = true;

        Mesh _mesh;
        ClothSystem _cloth;
        Vector3[] _vertices;
        Vector3[] _normals;
        int _particles;
        int _uploadedVersion = int.MinValue;
        Matrix4x4 _uploadedMatrix;

        public Mesh Mesh => _mesh;
        public ClothComponent Source { get => source; set { Unhook(); source = value; Hook(); } }
        public Vector2 UvPerMetre { get => uvPerMetre; set { uvPerMetre = value; if (_cloth != null) Build(_cloth); } }

        void OnEnable()
        {
            if (source == null) source = GetComponent<ClothComponent>();
            Hook();
        }

        void OnDisable()
        {
            Unhook();
        }

        void OnDestroy()
        {
            if (_mesh != null)
            {
                if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
            }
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

        void Build(ClothSystem cloth)
        {
            _cloth = cloth;
            if (cloth == null) return;
            if (_mesh == null)
            {
                _mesh = new Mesh { name = $"{name} (cloth)", hideFlags = HideFlags.DontSave };
                _mesh.MarkDynamic();
            }
            _mesh.Clear();
            _particles = cloth.ParticleCount;
            int sides = doubleSided ? 2 : 1;
            int vCount = _particles * sides;
            _mesh.indexFormat = vCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _vertices = new Vector3[vCount];
            _normals = new Vector3[vCount];

            var uvs = new Vector2[vCount];
            for (int k = 0; k < _particles; k++)
            {
                Vector2 uv = Vector2.zero;
                if (cloth.UVs != null) uv = new Vector2(cloth.UVs[k].X * uvPerMetre.x, cloth.UVs[k].Y * uvPerMetre.y);
                uvs[k] = uv;
                if (doubleSided) uvs[k + _particles] = uv;
            }

            var src = cloth.Triangles;
            var tris = new int[src.Length * sides];
            for (int t = 0; t < src.Length; t += 3)
            {
                tris[t] = src[t]; tris[t + 1] = src[t + 1]; tris[t + 2] = src[t + 2];
                if (!doubleSided) continue;
                int o = src.Length + t;
                tris[o] = src[t] + _particles; tris[o + 1] = src[t + 2] + _particles; tris[o + 2] = src[t + 1] + _particles;
            }

            cloth.EnsureNormals();
            WriteVertices();
            _uploadedVersion = cloth.StateVersion;
            _uploadedMatrix = transform.worldToLocalMatrix;
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.uv = uvs;
            _mesh.triangles = tris;
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        void LateUpdate()
        {
            if (_cloth == null || _mesh == null) return;
            if (source != null && source.Cloth != _cloth) { Build(source.Cloth); return; }
            if (_cloth.ParticleCount != _particles) { Build(_cloth); return; }
            // Nothing moved (sleeping cloth, paused clock, no step this frame): keep the uploaded mesh.
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            if (_cloth.StateVersion == _uploadedVersion && toLocal == _uploadedMatrix) return;
            _cloth.EnsureNormals(); // normals once per rendered frame (the cloth does not compute them every step)
            WriteVertices();
            _uploadedVersion = _cloth.StateVersion;
            _uploadedMatrix = toLocal;
            _mesh.SetVertices(_vertices);
            _mesh.SetNormals(_normals);
            _mesh.RecalculateBounds();
        }

        void WriteVertices()
        {
            var pos = _cloth.Positions;
            var nrm = _cloth.Normals;
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            bool identity = toLocal == Matrix4x4.identity;
            int n = _particles;
            for (int k = 0; k < n; k++)
            {
                Vector3 p = new Vector3(pos[k].X, pos[k].Y, pos[k].Z);
                Vector3 q = new Vector3(nrm[k].X, nrm[k].Y, nrm[k].Z);
                if (!identity)
                {
                    p = toLocal.MultiplyPoint3x4(p);
                    q = toLocal.MultiplyVector(q).normalized;
                }
                _vertices[k] = p;
                _normals[k] = q;
                if (!doubleSided) continue;
                _vertices[k + n] = p;
                _normals[k + n] = -q;
            }
        }
    }
}
