using System.Collections.Generic;
using Fifini.Core.Grass;
using Fifini.Core.Settings;
using UnityEngine;
using UnityEngine.Rendering;
using Fifini.Core.Diagnostics;
using Fifini.Runtime.Diagnostics;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// GPU grass over the modelled pitch area (<see cref="GrassLayout"/>), three LOD bands:
    ///   1. individual blades near the camera — GrassGenerate.compute fills an instance buffer every frame
    ///      (CPU chunk frustum culling, GPU per-blade frustum test, distance thinning, wind + trample bend),
    ///      drawn with <see cref="Graphics.RenderPrimitivesIndirect"/> and Fifini/GrassBlade;
    ///   2. shell layers at mid distance — Fifini/GrassShell, <see cref="Graphics.RenderPrimitives"/>;
    ///   3. the pitch ground far away (B4's; nothing drawn here).
    /// Density and LOD distances follow <see cref="SimSettings.GrassDensity"/> and <see cref="SimSettings.Quality"/>,
    /// read every frame. Time comes from the <see cref="SimulationHost"/> clock (slow motion and pause apply).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GrassSystem : MonoBehaviour
    {
        const int BladeStride = 48;    // sizeof(FifiniGrassBlade) in GrassCommon.hlsl
        const int GroupSize = 64;      // GROUP_SIZE in GrassGenerate.compute

        [Header("Assets (assigned by the scene step)")]
        public ComputeShader generateShader;
        public ComputeShader trampleShader;
        public Shader bladeShader;
        public Shader shellShader;

        [Header("Camera used for culling and LOD (default: Camera.main)")]
        public Camera targetCamera;

        [Header("Blades")]
        [Tooltip("Mean blade height, m.")] public float bladeHeight = 0.07f;
        [Range(0f, 0.8f)] public float heightVariation = 0.35f;
        [Tooltip("Blade width at the root, m.")] public float bladeWidth = 0.005f;
        [Range(0f, 0.6f)] public float lean = 0.25f;
        [Tooltip("Side of a culling chunk, m.")] public float chunkSize = 4f;
        public bool drawBlades = true;

        [Header("Shells (mid distance)")]
        public bool drawShells = true;
        [Tooltip("Height of the top shell, m.")] public float shellHeight = 0.06f;
        [Tooltip("Strands per metre in the shell pattern.")] public float strandsPerMetre = 40f;
        [Tooltip("Shell grid cell size, m (vertex wind sampling and cell culling).")] public float shellCellSize = 2f;

        [Header("Trample")]
        public bool trampleEnabled = true;
        [Tooltip("Recovery time constant τ, simulated seconds.")] public float recoveryTime = TrampleModel.DefaultRecoveryTime;
        [Tooltip("Extra objects that flatten the grass (the scene step adds the ball). GrassStamper components are used too.")]
        public List<Transform> trampleTargets = new List<Transform>();
        public float trampleTargetRadius = 0.11f;

        [Header("Look")]
        public Color rootColor = new Color(0.10f, 0.25f, 0.07f);
        public Color tipColor = new Color(0.36f, 0.58f, 0.20f);
        public Color variationColor = new Color(0.50f, 0.55f, 0.22f);
        public Color translucencyColor = new Color(0.75f, 1.0f, 0.35f);
        [Range(0f, 1f)] public float colorVariation = 0.35f;
        [Range(0f, 1f)] public float rootAO = 0.3f;
        [Range(0f, 2f)] public float translucency = 0.8f;
        [Range(0f, 1f)] public float sheen = 0.25f;

        /// <summary>Blades the GPU may have generated this frame (upper bound, CPU side): candidates in visible chunks.</summary>
        public int CandidateBlades { get; private set; }
        public int VisibleChunks { get; private set; }
        public GrassLayout Layout => _layout;
        public RenderTexture TrampleTexture => _trample?.Texture;

        static readonly int ChunksId = Shader.PropertyToID("_Chunks");
        static readonly int BladesId = Shader.PropertyToID("_Blades");
        static readonly int DrawArgsId = Shader.PropertyToID("_DrawArgs");
        static readonly int CapacityId = Shader.PropertyToID("_Capacity");
        static readonly int CandidatesId = Shader.PropertyToID("_CandidatesPerChunk");
        static readonly int CameraId = Shader.PropertyToID("_CameraPositionLod");
        static readonly int LodId = Shader.PropertyToID("_LodDistances");
        static readonly int PlanesId = Shader.PropertyToID("_FrustumPlanes");
        static readonly int ShapeId = Shader.PropertyToID("_BladeShape");
        static readonly int TrampleEnabledId = Shader.PropertyToID("_TrampleEnabled");
        static readonly int SegmentsId = Shader.PropertyToID("_BladeSegments");
        static readonly int ShellGridId = Shader.PropertyToID("_ShellGrid");
        static readonly int ShellLodId = Shader.PropertyToID("_ShellLod");

        GrassLayout _layout;
        GrassTrampleMap _trample;
        GraphicsBuffer _blades, _drawArgs, _chunks;
        Material _bladeMaterial, _shellMaterial;
        int _capacity, _generateKernel, _clampKernel;
        float _lastSimTime;
        bool _hasLastTime;
        Texture2D _blackTrample;

        readonly Plane[] _planes = new Plane[6];
        readonly Vector4[] _planeVectors = new Vector4[6];
        readonly uint[] _argsReset = new uint[4];
        Vector4[] _chunkData;
        readonly List<GrassTrampleMap.Stamp> _stamps = new List<GrassTrampleMap.Stamp>();
        readonly Dictionary<Transform, Vector3> _lastPositions = new Dictionary<Transform, Vector3>();
        readonly List<Transform> _stampSources = new List<Transform>();
        readonly List<float> _stampRadii = new List<float>();

        void OnEnable()
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                Debug.LogWarning("[FiFini] Grass needs compute shaders; disabled on this device.", this);
                enabled = false;
                return;
            }
            if (generateShader == null || trampleShader == null || bladeShader == null || shellShader == null)
            {
                Debug.LogWarning("[FiFini] GrassSystem is missing shader references (run FiFini ▸ Build Scene).", this);
                enabled = false;
                return;
            }

            _layout = new GrassLayout(chunkSize);
            _chunkData = new Vector4[_layout.ChunkCount];
            _chunks = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _layout.ChunkCount, 16);
            _drawArgs = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 4, sizeof(uint));
            _generateKernel = generateShader.FindKernel("Generate");
            _clampKernel = generateShader.FindKernel("ClampCount");
            _trample = new GrassTrampleMap(trampleShader);
            _bladeMaterial = new Material(bladeShader) { name = "Grass Blades (runtime)", hideFlags = HideFlags.HideAndDontSave };
            _shellMaterial = new Material(shellShader) { name = "Grass Shells (runtime)", hideFlags = HideFlags.HideAndDontSave };
            _blackTrample = new Texture2D(1, 1, TextureFormat.RGBAHalf, false, true) { hideFlags = HideFlags.HideAndDontSave };
            _blackTrample.SetPixel(0, 0, Color.clear);
            _blackTrample.Apply();
            _hasLastTime = false;
        }

        void OnDisable()
        {
            _blades?.Release(); _blades = null;
            _drawArgs?.Release(); _drawArgs = null;
            _chunks?.Release(); _chunks = null;
            _trample?.Dispose(); _trample = null;
            if (_bladeMaterial != null) Destroy(_bladeMaterial);
            if (_shellMaterial != null) Destroy(_shellMaterial);
            if (_blackTrample != null) Destroy(_blackTrample);
            _capacity = 0;
            _lastPositions.Clear();
        }

        void LateUpdate()
        {
            using (FifiniProfiling.Measure(SimSystem.Grass)) LateUpdateGrass();   // Stage D: profiler marker
        }

        void LateUpdateGrass()
        {
            var host = SimulationHost.Instance;
            SimSettings settings = host != null ? host.Settings : null;
            // Stage D: shared read-only profile (GrassQualityProfile.For allocated a new one every frame).
            var profile = SimQualityPreset.Shared(settings != null ? settings.Quality : SimQuality.High).Grass;
            float density = profile.EffectiveDensity(settings != null ? settings.GrassDensity : 600f);
            float simTime = host != null && host.Clock != null ? host.Clock.Time : 0f;
            float dt = _hasLastTime ? simTime - _lastSimTime : 0f;
            if (dt < 0f) { dt = 0f; _trample?.Clear(); }   // clock reset / replay rewind
            _lastSimTime = simTime;
            _hasLastTime = true;

            var area = new Vector4(_layout.MinX, _layout.MinZ, _layout.SizeX, _layout.SizeZ);
            Shader.SetGlobalVector(GrassTrampleMap.GlobalAreaId, area);
            var bounds = new Bounds(new Vector3(_layout.Center.X, 0.5f, _layout.Center.Z),
                new Vector3(_layout.SizeX + 2f, 1f + bladeHeight * 2f, _layout.SizeZ + 2f));

            UpdateTrample(profile, dt, area);
            ApplyLook(_bladeMaterial, translucency, sheen, 24f);
            ApplyLook(_shellMaterial, translucency * 0.6f, sheen * 0.6f, 16f);

            Camera cam = targetCamera != null ? targetCamera : Camera.main;
            if (cam == null) return;

            if (drawBlades && density > 0f)
                DrawBlades(cam, profile, density, area, simTime, settings, bounds);
            else { CandidateBlades = 0; VisibleChunks = 0; }

            if (drawShells && profile.ShellCount > 0)
                DrawShells(profile, bounds);
        }

        void UpdateTrample(GrassQualityProfile profile, float dt, Vector4 area)
        {
            if (!trampleEnabled)
            {
                Shader.SetGlobalTexture(GrassTrampleMap.GlobalMapId, _blackTrample);
                return;
            }
            _trample.Ensure(profile.TrampleResolution, _layout);

            _stampSources.Clear();
            _stampRadii.Clear();
            foreach (var t in trampleTargets)
                if (t != null && t.gameObject.activeInHierarchy) { _stampSources.Add(t); _stampRadii.Add(trampleTargetRadius); }
            foreach (var s in GrassStamper.Active)
                if (s != null && !_stampSources.Contains(s.transform)) { _stampSources.Add(s.transform); _stampRadii.Add(s.radius); }

            _stamps.Clear();
            for (int i = 0; i < _stampSources.Count && _stamps.Count < GrassTrampleMap.MaxStampers; i++)
            {
                Transform t = _stampSources[i];
                Vector3 p = t.position;
                Vector2 velocity = Vector2.zero;
                if (_lastPositions.TryGetValue(t, out var last) && dt > 1e-5f)
                    velocity = new Vector2(p.x - last.x, p.z - last.z) / dt;
                _lastPositions[t] = p;
                if (p.y - _stampRadii[i] > bladeHeight * 1.5f) continue;   // airborne: touches nothing
                _stamps.Add(new GrassTrampleMap.Stamp { Center = p, Radius = _stampRadii[i], Velocity = velocity });
            }

            _trample.Step(dt, recoveryTime, bladeHeight, area, _stamps);
        }

        void EnsureCapacity(int capacity)
        {
            capacity = Mathf.Max(1024, capacity);
            if (_blades != null && _capacity == capacity) return;
            _blades?.Release();
            _blades = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, BladeStride);
            _capacity = capacity;
        }

        void DrawBlades(Camera cam, GrassQualityProfile profile, float density, Vector4 area, float simTime,
            SimSettings settings, Bounds bounds)
        {
            EnsureCapacity(profile.MaxBlades);
            int candidates = GrassLod.CandidatesPerChunk(density, _layout.ChunkSize);
            if (candidates <= 0) return;
            float near = profile.BladeNearDistance, far = profile.BladeFarDistance;

            GeometryUtility.CalculateFrustumPlanes(cam, _planes);
            for (int i = 0; i < 6; i++)
                _planeVectors[i] = new Vector4(_planes[i].normal.x, _planes[i].normal.y, _planes[i].normal.z, _planes[i].distance);

            Vector3 camPos = cam.transform.position;
            var camNum = new System.Numerics.Vector3(camPos.x, camPos.y, camPos.z);
            float chunkHeight = bladeHeight * 2f + 0.05f;
            int visible = 0;
            long total = 0;
            for (int cz = 0; cz < _layout.ChunksZ; cz++)
            for (int cx = 0; cx < _layout.ChunksX; cx++)
            {
                float dist = _layout.DistanceToChunk(cx, cz, camNum, chunkHeight);
                float factor = GrassLod.DensityFactor(dist, near, far);
                if (factor <= 0f) continue;
                var min = _layout.ChunkMin(cx, cz);
                var box = new Bounds(new Vector3(min.X + _layout.ChunkSize * 0.5f, chunkHeight * 0.5f, min.Y + _layout.ChunkSize * 0.5f),
                    new Vector3(_layout.ChunkSize, chunkHeight, _layout.ChunkSize));
                if (!GeometryUtility.TestPlanesAABB(_planes, box)) continue;
                int chunkCandidates = Mathf.Min(candidates, Mathf.CeilToInt(candidates * factor) + 1);
                _chunkData[visible++] = new Vector4(min.X, min.Y, _layout.ChunkSize, chunkCandidates);
                total += chunkCandidates;
            }
            VisibleChunks = visible;
            CandidateBlades = (int)System.Math.Min(total, int.MaxValue);
            if (visible == 0) return;

            _chunks.SetData(_chunkData, 0, 0, visible);
            _argsReset[0] = (uint)profile.VerticesPerBlade;
            _argsReset[1] = 0; _argsReset[2] = 0; _argsReset[3] = 0;
            _drawArgs.SetData(_argsReset);

            var cs = generateShader;
            WindComputeParams.Push(cs, settings != null ? settings.Wind : null, simTime);
            cs.SetVector(GrassTrampleMap.GlobalAreaId, area);
            cs.SetInt(CapacityId, _capacity);
            cs.SetInt(CandidatesId, candidates);
            cs.SetVector(CameraId, new Vector4(camPos.x, camPos.y, camPos.z, 0f));
            cs.SetVector(LodId, new Vector4(near, far, 0f, 0f));
            cs.SetVectorArray(PlanesId, _planeVectors);
            cs.SetVector(ShapeId, new Vector4(bladeHeight, heightVariation, bladeWidth, lean));
            bool trample = trampleEnabled && _trample.Texture != null;
            cs.SetFloat(TrampleEnabledId, trample ? 1f : 0f);
            cs.SetTexture(_generateKernel, GrassTrampleMap.GlobalMapId, trample ? (Texture)_trample.Texture : _blackTrample);
            cs.SetBuffer(_generateKernel, ChunksId, _chunks);
            cs.SetBuffer(_generateKernel, BladesId, _blades);
            cs.SetBuffer(_generateKernel, DrawArgsId, _drawArgs);
            cs.SetBuffer(_clampKernel, DrawArgsId, _drawArgs);

            int groupsX = Mathf.Clamp((candidates + GroupSize - 1) / GroupSize, 1, 65535);
            cs.Dispatch(_generateKernel, groupsX, visible, 1);
            cs.Dispatch(_clampKernel, 1, 1, 1);

            _bladeMaterial.SetBuffer(BladesId, _blades);
            _bladeMaterial.SetFloat(SegmentsId, Mathf.Clamp(profile.BladeSegments, 1, 8));
            var rp = new RenderParams(_bladeMaterial)
            {
                worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                layer = gameObject.layer,
            };
            Graphics.RenderPrimitivesIndirect(rp, MeshTopology.Triangles, _drawArgs, 1, 0);
        }

        void DrawShells(GrassQualityProfile profile, Bounds bounds)
        {
            int cellsX = Mathf.Max(1, Mathf.CeilToInt(_layout.SizeX / Mathf.Max(0.5f, shellCellSize)));
            int cellsZ = Mathf.Max(1, Mathf.CeilToInt(_layout.SizeZ / Mathf.Max(0.5f, shellCellSize)));
            float start = drawBlades ? profile.ShellStartDistance : 0f;
            _shellMaterial.SetVector(ShellGridId, new Vector4(cellsX, cellsZ, profile.ShellCount, shellHeight));
            _shellMaterial.SetVector(ShellLodId, new Vector4(start, profile.ShellEndDistance, strandsPerMetre,
                trampleEnabled && _trample.Texture != null ? 1f : 0f));
            var rp = new RenderParams(_shellMaterial)
            {
                worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                layer = gameObject.layer,
            };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, cellsX * cellsZ * 6, profile.ShellCount);
        }

        void ApplyLook(Material m, float translucencyValue, float sheenValue, float sheenPower)
        {
            m.SetColor("_BaseColor", rootColor);
            m.SetColor("_TipColor", tipColor);
            m.SetColor("_DryColor", variationColor);
            m.SetColor("_TranslucencyColor", translucencyColor);
            m.SetFloat("_ColorVariation", colorVariation);
            m.SetFloat("_RootAO", rootAO);
            m.SetFloat("_Translucency", translucencyValue);
            m.SetFloat("_SheenStrength", sheenValue);
            m.SetFloat("_SheenPower", sheenPower);
        }
    }
}
