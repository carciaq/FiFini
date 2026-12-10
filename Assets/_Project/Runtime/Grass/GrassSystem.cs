using Fifini.Core.Grass;
using Fifini.Core.Settings;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// Shell grass around the goal and the penalty area (<see cref="GrassLayout"/>): a few stacked, alpha-tested
    /// layers (<c>Fifini/GrassShell</c>) in one mesh drawn by this object's <see cref="MeshRenderer"/>; the pitch ground
    /// (stripes + lines) shows everywhere else. Wind sway comes from the shared GPU wind (<c>FifiniWind</c>, globals
    /// pushed by the <see cref="SimulationHost"/>, so slow motion and pause apply). No compute shaders, no per-blade
    /// work and no per-frame CPU cost beyond a quality check: layer count, strand density and fade distance follow
    /// <see cref="SimQualityPreset"/> (<see cref="GrassQualityProfile"/>).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class GrassSystem : MonoBehaviour
    {
        [Header("Assets (assigned by the scene step)")]
        public Shader shellShader;
        [Tooltip("Pitch ground material: its mowing-stripe settings are copied to the grass.")]
        public Material pitchMaterial;

        [Header("Shape")]
        [Tooltip("Height of the top shell, m.")] public float grassHeight = 0.05f;

        [Header("Look")]
        public Color rootColor = new Color(0.10f, 0.25f, 0.07f);
        public Color tipColor = new Color(0.36f, 0.58f, 0.20f);
        public Color variationColor = new Color(0.50f, 0.55f, 0.22f);
        public Color translucencyColor = new Color(0.75f, 1.0f, 0.35f);
        [Range(0f, 1f)] public float colorVariation = 0.35f;
        [Range(0f, 1f)] public float rootAO = 0.3f;
        [Range(0f, 2f)] public float translucency = 0.5f;
        [Range(0f, 1f)] public float sheen = 0.15f;

        /// <summary>Shell layers in the current mesh.</summary>
        public int ShellLayers { get; private set; }

        /// <summary>Strands per m² of the current quality (perf HUD).</summary>
        public float StrandDensity { get; private set; }

        public GrassLayout Layout => _layout;

        // ---- compatibility with readers outside Runtime/Grass (Runtime/Diagnostics/BenchmarkRunner, Runtime/Focus) ----
        /// <summary>Always 0: there are no individual blades any more (kept for the benchmark CSV column).</summary>
        public int CandidateBlades => 0;
        /// <summary>Always 0: no chunk culling any more.</summary>
        public int VisibleChunks => 0;
        /// <summary>Grass height, m (old name).</summary>
        public float bladeHeight => grassHeight;
        /// <summary>Always 0: no trample map any more.</summary>
        public float recoveryTime => 0f;

        static readonly int ShellHeightId = Shader.PropertyToID("_ShellHeight");
        static readonly int ShellCountId = Shader.PropertyToID("_ShellCount");
        static readonly int StrandsId = Shader.PropertyToID("_StrandsPerMetre");
        static readonly int FadeId = Shader.PropertyToID("_ShellFadeDistance");
        static readonly string[] StripeProperties = { "_StripeWidth", "_StripeContrast", "_StripeViewDependence", "_CrossStripes" };

        GrassLayout _layout;
        Mesh _mesh;
        Material _material;
        GrassQualityProfile _profile;
        SimQuality _quality;
        bool _built;

        void OnEnable()
        {
            if (shellShader == null)
            {
                Debug.LogWarning("[FiFini] GrassSystem has no shell shader (run FiFini ▸ Build Scene).", this);
                enabled = false;
                return;
            }
            _material = new Material(shellShader) { name = "Grass Shells (runtime)", hideFlags = HideFlags.HideAndDontSave };
            var r = GetComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.allowOcclusionWhenDynamic = false;
            _built = false;
            Refresh(CurrentQuality());
        }

        void OnDisable()
        {
            var filter = GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh == _mesh) filter.sharedMesh = null;
            var r = GetComponent<MeshRenderer>();
            if (r != null && r.sharedMaterial == _material) r.sharedMaterial = null;
            DestroyOwned(_mesh); _mesh = null;
            DestroyOwned(_material); _material = null;
            _built = false;
        }

        void OnValidate()
        {
            if (_material != null) ApplyMaterial();
        }

        void Update()
        {
            var level = CurrentQuality();
            if (!_built || level != _quality) Refresh(level);
        }

        static SimQuality CurrentQuality()
        {
            var host = SimulationHost.Instance;
            return host != null && host.Settings != null ? host.Settings.Quality : SimQuality.High;
        }

        /// <summary>Rebuilds the mesh (only if the layer count or cell size changed) and the material values.</summary>
        public void Refresh(SimQuality level)
        {
            var profile = SimQualityPreset.Shared(level).Grass;
            bool rebuild = !_built || _profile == null || _mesh == null ||
                           profile.ValidShellCount != _profile.ValidShellCount ||
                           !Mathf.Approximately(profile.CellSize, _profile.CellSize);
            _profile = profile;
            _quality = level;
            if (rebuild) BuildMesh();
            ApplyMaterial();
            _built = true;
        }

        void BuildMesh()
        {
            _layout = new GrassLayout(_profile.CellSize);
            _layout.BuildShellMesh(_profile.ValidShellCount, out var positions, out var uvs, out var indices);
            var vertices = new Vector3[positions.Length];
            var uv = new Vector2[uvs.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                vertices[i] = new Vector3(positions[i].X, positions[i].Y, positions[i].Z);
                uv[i] = new Vector2(uvs[i].X, uvs[i].Y);
            }

            if (_mesh == null)
                _mesh = new Mesh { name = "Grass Shells", hideFlags = HideFlags.HideAndDontSave };
            else
                _mesh.Clear();
            _mesh.indexFormat = vertices.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _mesh.vertices = vertices;
            _mesh.uv = uv;
            _mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);
            // The shader lifts the layers up to grassHeight: bounds must include them (the wind only shifts the pattern).
            var c = _layout.Center;
            _mesh.bounds = new Bounds(new Vector3(c.X, grassHeight * 0.5f + 0.05f, c.Z),
                new Vector3(_layout.SizeX, grassHeight + 0.2f, _layout.SizeZ));
            _mesh.UploadMeshData(true);
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            ShellLayers = _profile.ValidShellCount;
        }

        void ApplyMaterial()
        {
            var m = _material;
            m.SetColor("_BaseColor", rootColor);
            m.SetColor("_TipColor", tipColor);
            m.SetColor("_DryColor", variationColor);
            m.SetColor("_TranslucencyColor", translucencyColor);
            m.SetFloat("_ColorVariation", colorVariation);
            m.SetFloat("_RootAO", rootAO);
            m.SetFloat("_Translucency", translucency);
            m.SetFloat("_SheenStrength", sheen);
            m.SetFloat(ShellHeightId, Mathf.Max(0.005f, grassHeight));
            if (_profile != null)
            {
                m.SetFloat(ShellCountId, _profile.ValidShellCount);
                m.SetFloat(StrandsId, Mathf.Max(1f, _profile.StrandsPerMetre));
                m.SetFloat(FadeId, Mathf.Max(1f, _profile.ShellFadeDistance));
                StrandDensity = _profile.StrandsPerSquareMetre;
            }
            if (pitchMaterial != null)
                foreach (var name in StripeProperties)
                    if (pitchMaterial.HasProperty(name)) m.SetFloat(name, pitchMaterial.GetFloat(name));
        }

        static void DestroyOwned(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }
    }
}
