using Fifini.Core.Game;
using Fifini.Core.SetPieces;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime.Game
{
    /// <summary>
    /// G3c: glowing, semi-transparent panel over the current level's target zone (<see cref="LevelTarget.Zone"/>) in the
    /// goal mouth, drawn with <c>Fifini/GoalZone</c> (Rendering/Game/Zones). Shown only while the level has a zone (and
    /// a run is on: hidden in Menu and GameOver); pulses gently; flashes brighter when a goal lands inside the zone
    /// (<see cref="IGameSession.ShotResolved"/> + <see cref="GameSession.CountsForTarget"/>).
    /// <para>Geometry: the zone's (u, v) are ball-centre coordinates (<see cref="PitchGeometry.GoalMouthPoint"/>); an
    /// inner edge sits exactly at that point, an edge on the goal-mouth boundary (u or v = 0 or 1) is extended by the
    /// ball radius to the post, crossbar or ground so the panel fills the corner. The panel stands
    /// <see cref="DepthBehindLine"/> behind the goal line (−Z), so a ball crossing the line passes through it.
    /// No collider, no shadows.</para>
    /// <para>Finds the director through <see cref="GameDirectorLocator"/> (it may appear later or be replaced).</para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class GoalZoneVisual : MonoBehaviour
    {
        [SerializeField] Material material;

        [Header("Placement")]
        [Tooltip("Distance behind the goal line (toward the net), m.")]
        [SerializeField] float depthBehindLine = 0.08f;
        [Tooltip("Ball radius used by the zone's (u, v) mapping, m.")]
        [SerializeField] float ballRadius = 0.11f;

        [Header("Look")]
        [ColorUsage(false, true)]
        [SerializeField] Color color = new Color(1.6f, 1.25f, 0.35f, 1f);
        [Tooltip("Pulse frequency, Hz.")]
        [SerializeField] float pulseFrequency = 0.8f;
        [Tooltip("Pulse depth (0 = steady, 1 = fades out completely).")]
        [Range(0f, 1f)] [SerializeField] float pulseDepth = 0.3f;
        [Tooltip("Seconds the flash takes to fade after a goal inside the zone.")]
        [SerializeField] float flashSeconds = 0.9f;
        [Tooltip("Seconds to fade in / out when the zone appears or goes away.")]
        [SerializeField] float fadeSeconds = 0.25f;

        static readonly int ZoneColorId = Shader.PropertyToID("_ZoneColor");
        static readonly int ZoneSizeId = Shader.PropertyToID("_ZoneSize");
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int FlashId = Shader.PropertyToID("_Flash");

        MeshRenderer _renderer;
        MeshFilter _filter;
        Mesh _mesh;
        MaterialPropertyBlock _block;
        IGameSession _session;
        bool _subscribed;
        bool _wanted;
        float _visibility;
        float _flash;
        Vector2 _size = Vector2.one;

        public Material Material { get => material; set { material = value; if (_renderer != null) _renderer.sharedMaterial = value; } }
        public float DepthBehindLine { get => depthBehindLine; set => depthBehindLine = value; }

        /// <summary>True while the panel is meant to be visible (the current level has a zone and a run is on).</summary>
        public bool Showing => _wanted;

        /// <summary>The zone currently shown (null when hidden).</summary>
        public GoalZone Zone { get; private set; }

        void Awake() => EnsureRenderer();

        void OnEnable()
        {
            EnsureRenderer();
            GameDirectorLocator.Changed += Bind;
            Bind(GameDirectorLocator.Current);
        }

        void OnDisable()
        {
            GameDirectorLocator.Changed -= Bind;
            Unsubscribe();
            _session = null;
            _wanted = false;
            _visibility = 0f;
            if (_renderer != null) _renderer.enabled = false;
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }

        void EnsureRenderer()
        {
            if (_renderer != null) return;
            _filter = GetComponent<MeshFilter>();
            if (_filter == null) _filter = gameObject.AddComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();
            if (_renderer == null) _renderer = gameObject.AddComponent<MeshRenderer>();
            _mesh = BuildQuad();
            _filter.sharedMesh = _mesh;
            _renderer.sharedMaterial = material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            _renderer.allowOcclusionWhenDynamic = false;
            _renderer.enabled = false;
            foreach (var c in GetComponents<Collider>()) c.enabled = false;
            _block = new MaterialPropertyBlock();
        }

        /// <summary>Unit quad in the local XY plane (0..1), facing ±Z (the shader draws both sides), UV = position.</summary>
        static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "GoalZoneQuad" };
            mesh.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontSave;
            return mesh;
        }

        void Bind(IGameDirector director)
        {
            Unsubscribe();
            _session = director?.Session;
            if (_session != null)
            {
                _session.PhaseChanged += OnPhaseChanged;
                _session.ShotResolved += OnShotResolved;
                _subscribed = true;
            }
            Refresh();
        }

        void Unsubscribe()
        {
            if (_subscribed && _session != null)
            {
                _session.PhaseChanged -= OnPhaseChanged;
                _session.ShotResolved -= OnShotResolved;
            }
            _subscribed = false;
        }

        void OnPhaseChanged(GamePhase from, GamePhase to) => Refresh();

        void OnShotResolved(ShotResult result)
        {
            if (_session == null || !_wanted) return;
            if (result.IsGoal && GameSession.CountsForTarget(_session.CurrentLevel, result)) _flash = 1f;
        }

        /// <summary>Reads the current level and phase and places / shows / hides the panel.</summary>
        public void Refresh()
        {
            GoalZone zone = null;
            if (_session != null && _session.Phase != GamePhase.Menu && _session.Phase != GamePhase.GameOver)
            {
                var level = _session.CurrentLevel;
                if (level != null && level.Target != null && level.Target.Zone != null && level.Target.Zone.IsValid)
                    zone = level.Target.Zone;
            }
            if (zone != Zone && zone != null) Place(zone);
            Zone = zone;
            _wanted = zone != null;
            if (!_wanted) _flash = 0f;
        }

        /// <summary>Puts the panel over <paramref name="zone"/> (world rectangle on the plane z = −depth).</summary>
        void Place(GoalZone zone)
        {
            ZoneRect(zone, ballRadius, out Vector2 min, out Vector2 max);
            _size = new Vector2(Mathf.Max(0.01f, max.x - min.x), Mathf.Max(0.01f, max.y - min.y));
            transform.SetPositionAndRotation(new Vector3(min.x, min.y, -Mathf.Abs(depthBehindLine)), Quaternion.identity);
            var parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            transform.localScale = new Vector3(_size.x / Mathf.Max(1e-4f, parentScale.x), _size.y / Mathf.Max(1e-4f, parentScale.y), 1f);
        }

        /// <summary>
        /// World X/Y rectangle of <paramref name="zone"/> on the goal-line plane: inner edges at
        /// <see cref="PitchGeometry.GoalMouthPoint"/>, edges on the goal-mouth boundary extended by the ball radius to the
        /// posts / crossbar / ground.
        /// </summary>
        public static void ZoneRect(GoalZone zone, float ballRadius, out Vector2 min, out Vector2 max)
        {
            var lo = PitchGeometry.GoalMouthPoint(zone.UMin, zone.VMin, ballRadius);
            var hi = PitchGeometry.GoalMouthPoint(zone.UMax, zone.VMax, ballRadius);
            min = new Vector2(lo.X, lo.Y);
            max = new Vector2(hi.X, hi.Y);
            const float eps = 1e-4f;
            if (zone.UMin <= eps) min.x = -PitchGeometry.GoalWidth / 2f;
            if (zone.UMax >= 1f - eps) max.x = PitchGeometry.GoalWidth / 2f;
            if (zone.VMin <= eps) min.y = 0f;
            if (zone.VMax >= 1f - eps) max.y = PitchGeometry.GoalHeight;
        }

        void Update()
        {
            if (_renderer == null) return;
            float dt = Time.unscaledDeltaTime;
            float fadeRate = fadeSeconds > 1e-3f ? dt / fadeSeconds : 1f;
            _visibility = Mathf.MoveTowards(_visibility, _wanted ? 1f : 0f, fadeRate);
            if (flashSeconds > 1e-3f) _flash = Mathf.Max(0f, _flash - dt / flashSeconds);
            else _flash = 0f;

            bool visible = _visibility > 1e-3f && material != null;
            if (_renderer.enabled != visible) _renderer.enabled = visible;
            if (!visible) return;

            float pulse = 1f - pulseDepth * 0.5f * (1f + Mathf.Sin(Time.unscaledTime * pulseFrequency * 2f * Mathf.PI));
            float flash = _flash * _flash;
            _renderer.GetPropertyBlock(_block);
            _block.SetColor(ZoneColorId, color);
            _block.SetVector(ZoneSizeId, new Vector4(_size.x, _size.y, 0f, 0f));
            _block.SetFloat(IntensityId, _visibility * (pulse + 1.5f * flash));
            _block.SetFloat(FlashId, _visibility * flash);
            _renderer.SetPropertyBlock(_block);
        }
    }
}
