using System.Collections.Generic;
using Fifini.Core.Settings;
using UnityEngine;
using UnityEngine.Rendering;
using DebugOverlay = Fifini.Core.Settings.DebugOverlay;

namespace Fifini.Runtime.Shading
{
    /// <summary>
    /// Barycentric wireframe over every visible mesh while <see cref="SimSettings.Overlays"/> has
    /// <see cref="DebugOverlay.Wireframe"/> (or <see cref="forceVisible"/>). Each mesh is drawn a second time with
    /// <c>Fifini/Wireframe</c> on a copy built by <see cref="BarycentricMesh"/>, so it works on any material and needs
    /// no geometry shader.
    ///
    /// Copies are cached per mesh and rebuilt when the vertex count or bounds change, which covers meshes rewritten
    /// every frame (cloth). Skinned meshes are baked each frame. Meshes that are not readable, and procedural draws
    /// (GPU grass), are skipped. F5 toggles the overlay in play mode.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)] // after renderers that rewrite their meshes in LateUpdate (cloth)
    public sealed class WireframeOverlay : MonoBehaviour
    {
        [Tooltip("Fifini/Wireframe. Assigned by the scene build so player builds include the shader.")]
        [SerializeField] Shader wireframeShader;
        [SerializeField] Color wireColor = new Color(0.2f, 1f, 0.6f, 0.9f);
        [SerializeField] [Range(0.5f, 4f)] float wireWidth = 1.2f;
        [Tooltip("Meshes with more vertices are skipped (stands and other dense static geometry).")]
        [SerializeField] int maxVerticesPerMesh = 150000;
        [Tooltip("Seconds between scans for new renderers.")]
        [SerializeField] float rescanInterval = 1f;
        [Tooltip("Draw the wireframe even if SimSettings doesn't ask for it.")]
        [SerializeField] bool forceVisible;
        [Tooltip("F5 toggles DebugOverlay.Wireframe in SimSettings (play mode).")]
        [SerializeField] bool keyboardShortcut = true;

        struct Target
        {
            public Renderer Renderer;
            public MeshFilter Filter;
            public SkinnedMeshRenderer Skinned;
        }

        sealed class CacheEntry
        {
            public Mesh Wire;
            public int VertexCount;
            public Bounds Bounds;
            public bool Valid;
            public int LastUsedFrame;
        }

        readonly List<Target> _targets = new List<Target>();
        readonly Dictionary<Mesh, CacheEntry> _cache = new Dictionary<Mesh, CacheEntry>();
        readonly Dictionary<SkinnedMeshRenderer, Mesh> _baked = new Dictionary<SkinnedMeshRenderer, Mesh>();
        readonly Dictionary<SkinnedMeshRenderer, Mesh> _bakedWire = new Dictionary<SkinnedMeshRenderer, Mesh>();
        readonly List<Mesh> _stale = new List<Mesh>();
        Material _material;
        float _nextScan;

        static readonly int WireColorId = Shader.PropertyToID("_WireColor");
        static readonly int WireWidthId = Shader.PropertyToID("_WireWidth");

        public Shader WireframeShader { get => wireframeShader; set => wireframeShader = value; }
        public bool ForceVisible { get => forceVisible; set => forceVisible = value; }
        public Color WireColor { get => wireColor; set => wireColor = value; }

        /// <summary>Meshes drawn in the last frame the overlay was on.</summary>
        public int DrawnLastFrame { get; private set; }

        /// <summary>True when the overlay is drawn this frame.</summary>
        public bool IsVisible
        {
            get
            {
                if (forceVisible) return true;
                var host = SimulationHost.Instance;
                return host != null && host.Settings != null && host.Settings.Has(DebugOverlay.Wireframe);
            }
        }

        void OnDisable()
        {
            ReleaseAll();
        }

        void LateUpdate()
        {
            if (keyboardShortcut && ShadingInput.FunctionKeyPressed(5)) ToggleSetting();
            DrawnLastFrame = 0;
            if (!IsVisible) return;
            if (!EnsureMaterial()) return;

            if (Time.unscaledTime >= _nextScan || _targets.Count == 0)
            {
                _nextScan = Time.unscaledTime + Mathf.Max(0.1f, rescanInterval);
                Rescan();
            }

            _material.SetColor(WireColorId, wireColor);
            _material.SetFloat(WireWidthId, wireWidth);
            var rp = new RenderParams(_material)
            {
                layer = gameObject.layer,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
            };

            int frame = Time.frameCount;
            for (int i = 0; i < _targets.Count; i++)
            {
                var t = _targets[i];
                var r = t.Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.isVisible) continue;

                if (t.Skinned != null)
                {
                    var wire = BakeSkinned(t.Skinned);
                    if (wire == null) continue;
                    var tr = t.Skinned.transform;
                    Graphics.RenderMesh(rp, wire, 0, Matrix4x4.TRS(tr.position, tr.rotation, Vector3.one));
                    DrawnLastFrame++;
                }
                else if (t.Filter != null)
                {
                    var wire = WireFor(t.Filter.sharedMesh, frame);
                    if (wire == null) continue;
                    Graphics.RenderMesh(rp, wire, 0, r.localToWorldMatrix);
                    DrawnLastFrame++;
                }
            }

            if ((frame & 255) == 0) DropUnused(frame);
        }

        void ToggleSetting()
        {
            var host = SimulationHost.Instance;
            if (host != null && host.Settings != null) host.Settings.Overlays ^= DebugOverlay.Wireframe;
            else forceVisible = !forceVisible;
        }

        bool EnsureMaterial()
        {
            if (_material != null) return true;
            if (wireframeShader == null) wireframeShader = Shader.Find("Fifini/Wireframe");
            if (wireframeShader == null) return false;
            _material = new Material(wireframeShader) { name = "Fifini Wireframe (runtime)", hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        void Rescan()
        {
            _targets.Clear();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (UsesWireframe(r)) continue;
                if (r is SkinnedMeshRenderer skinned)
                {
                    if (skinned.sharedMesh != null) _targets.Add(new Target { Renderer = r, Skinned = skinned });
                }
                else if (r is MeshRenderer)
                {
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter != null) _targets.Add(new Target { Renderer = r, Filter = filter });
                }
            }
        }

        bool UsesWireframe(Renderer r)
        {
            var m = r.sharedMaterial;
            return m != null && m.shader == wireframeShader;
        }

        Mesh WireFor(Mesh mesh, int frame)
        {
            if (mesh == null || !mesh.isReadable || mesh.vertexCount == 0 || mesh.vertexCount > maxVerticesPerMesh) return null;
            if (!_cache.TryGetValue(mesh, out var entry))
            {
                entry = new CacheEntry
                {
                    Wire = new Mesh { name = mesh.name + " (wireframe)", hideFlags = HideFlags.HideAndDontSave },
                };
                entry.Wire.MarkDynamic();
                _cache[mesh] = entry;
            }
            entry.LastUsedFrame = frame;
            if (!entry.Valid || entry.VertexCount != mesh.vertexCount || entry.Bounds != mesh.bounds)
            {
                entry.Valid = BarycentricMesh.Build(mesh, entry.Wire);
                entry.VertexCount = mesh.vertexCount;
                entry.Bounds = mesh.bounds;
            }
            return entry.Valid ? entry.Wire : null;
        }

        Mesh BakeSkinned(SkinnedMeshRenderer skinned)
        {
            var source = skinned.sharedMesh;
            if (source == null || source.vertexCount > maxVerticesPerMesh) return null;
            if (!_baked.TryGetValue(skinned, out var baked) || baked == null)
            {
                baked = new Mesh { name = skinned.name + " (baked)", hideFlags = HideFlags.HideAndDontSave };
                _baked[skinned] = baked;
            }
            if (!_bakedWire.TryGetValue(skinned, out var wire) || wire == null)
            {
                wire = new Mesh { name = skinned.name + " (wireframe)", hideFlags = HideFlags.HideAndDontSave };
                wire.MarkDynamic();
                _bakedWire[skinned] = wire;
            }
            skinned.BakeMesh(baked, true);
            return BarycentricMesh.Build(baked, wire) ? wire : null;
        }

        void DropUnused(int frame)
        {
            _stale.Clear();
            foreach (var pair in _cache)
                if (pair.Key == null || frame - pair.Value.LastUsedFrame > 600) _stale.Add(pair.Key);
            foreach (var key in _stale)
            {
                if (_cache.TryGetValue(key, out var entry)) DestroyMesh(entry.Wire);
                _cache.Remove(key);
            }
        }

        void ReleaseAll()
        {
            foreach (var entry in _cache.Values) DestroyMesh(entry.Wire);
            _cache.Clear();
            foreach (var m in _baked.Values) DestroyMesh(m);
            _baked.Clear();
            foreach (var m in _bakedWire.Values) DestroyMesh(m);
            _bakedWire.Clear();
            if (_material != null)
            {
                if (Application.isPlaying) Destroy(_material); else DestroyImmediate(_material);
                _material = null;
            }
            _targets.Clear();
        }

        static void DestroyMesh(Mesh m)
        {
            if (m == null) return;
            if (Application.isPlaying) Destroy(m); else DestroyImmediate(m);
        }
    }
}
