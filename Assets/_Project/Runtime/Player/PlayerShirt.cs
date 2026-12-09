using System.Collections.Generic;
using Fifini.Core.Player;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>How the player's shirt is animated.</summary>
    public enum ShirtSimulation
    {
        /// <summary>Our mass-spring cloth (<see cref="PlayerShirtCloth"/>) following the skinned shirt.</summary>
        FifiniCloth,
        /// <summary>Unity's built-in Cloth component on the skinned shirt (comparison).</summary>
        UnityCloth,
        /// <summary>Plain skinning, no simulation (reference).</summary>
        Skinned,
    }

    /// <summary>
    /// Switches the shirt between our cloth, Unity Cloth and plain skinning (the "our cloth vs Unity Cloth" comparison).
    /// All three use the same generated shirt mesh, kit material and body capsules.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerShirt : MonoBehaviour
    {
        static readonly List<PlayerShirt> All = new List<PlayerShirt>();

        [SerializeField] ShirtSimulation mode = ShirtSimulation.FifiniCloth;
        [SerializeField] PlayerShirtCloth fifiniCloth;
        [SerializeField] SkinnedMeshRenderer skinnedShirt;
        [SerializeField] UnityClothShirt unityCloth;

        public ShirtSimulation Mode
        {
            get => mode;
            set { mode = value; Apply(); }
        }

        public PlayerShirtCloth FifiniCloth => fifiniCloth;

        public void Configure(PlayerShirtCloth ours, SkinnedMeshRenderer skinned, UnityClothShirt unity, ShirtSimulation start)
        {
            fifiniCloth = ours;
            skinnedShirt = skinned;
            unityCloth = unity;
            mode = start;
            Apply();
        }

        void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            Apply();
        }

        void OnDisable() => All.Remove(this);

        void Apply()
        {
            bool ours = mode == ShirtSimulation.FifiniCloth;
            if (fifiniCloth != null && fifiniCloth.gameObject.activeSelf != ours) fifiniCloth.gameObject.SetActive(ours);
            if (skinnedShirt != null) skinnedShirt.enabled = !ours;
            if (unityCloth != null) unityCloth.SetSimulating(mode == ShirtSimulation.UnityCloth);
        }

        /// <summary>Cycles every shirt in the scene: ours → Unity Cloth → skinned → ours.</summary>
        public static ShirtSimulation CycleAll()
        {
            ShirtSimulation next = ShirtSimulation.FifiniCloth;
            if (All.Count > 0) next = (ShirtSimulation)(((int)All[0].mode + 1) % 3);
            foreach (var s in All) s.Mode = next;
            return next;
        }
    }

    /// <summary>
    /// Unity Cloth on the skinned shirt, set up like ours for a fair comparison: per-vertex max distance from the
    /// same stiffness map (UV2.x), the same body capsules as colliders, and the simulated wind applied as an
    /// external + random acceleration (Unity Cloth has no per-triangle aerodynamics). Note: Unity Cloth steps with
    /// Unity's frame time, not the simulation clock; it is frozen while the simulation is paused, but slow motion
    /// and replay do not apply to it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SkinnedMeshRenderer))]
    public sealed class UnityClothShirt : MonoBehaviour
    {
        [SerializeField] BodyCapsules capsules;
        [SerializeField] float torsoMaxDistance = 0.05f;
        [SerializeField] float sleeveMaxDistance = 0.035f;
        [SerializeField] float exponent = 1.5f;
        [Tooltip("Cloth acceleration per m/s of wind (crude drag).")]
        [SerializeField] float windAcceleration = 0.6f;

        UnityEngine.Cloth _cloth;
        bool _configured;
        bool _simulating;

        public void Configure(BodyCapsules colliders) => capsules = colliders;

        public void SetSimulating(bool on)
        {
            _simulating = on;
            if (!Application.isPlaying)
            {
                var c = GetComponent<UnityEngine.Cloth>();
                if (c != null) c.enabled = false;
                return;
            }
            if (on) EnsureCloth();
            if (_cloth != null) _cloth.enabled = on;
        }

        void EnsureCloth()
        {
            if (_cloth == null) _cloth = GetComponent<UnityEngine.Cloth>();
            if (_cloth == null) _cloth = gameObject.AddComponent<UnityEngine.Cloth>();
            if (_configured) return;
            _configured = true;

            var smr = GetComponent<SkinnedMeshRenderer>();
            var mesh = smr.sharedMesh;
            _cloth.useGravity = true;
            _cloth.stretchingStiffness = 0.95f;
            _cloth.bendingStiffness = 0.25f;
            _cloth.damping = 0.1f;
            _cloth.friction = 0.4f;
            _cloth.worldVelocityScale = 0.5f;
            _cloth.worldAccelerationScale = 1f;
            _cloth.clothSolverFrequency = 120f;
            if (capsules != null) _cloth.capsuleColliders = capsules.EnsureUnityColliders();

            // Cloth welds coincident vertices, so its vertex list can be shorter than the mesh's: map each cloth
            // vertex to the nearest mesh vertex (bind-pose positions) to read the stiffness.
            if (mesh == null || !mesh.isReadable) return;
            var meshVerts = mesh.vertices;
            var uv2 = new List<Vector2>();
            mesh.GetUVs(1, uv2);
            var clothVerts = _cloth.vertices;
            var coeffs = _cloth.coefficients;
            for (int i = 0; i < coeffs.Length && i < clothVerts.Length; i++)
            {
                int best = i < meshVerts.Length && clothVerts.Length == meshVerts.Length ? i : Nearest(meshVerts, clothVerts[i]);
                float stiffness = best < uv2.Count ? uv2[best].x : 1f;
                bool sleeve = best < uv2.Count && uv2[best].y > 0.5f;
                coeffs[i].maxDistance = ShirtMaxDistance.FromStiffness(stiffness, sleeve ? sleeveMaxDistance : torsoMaxDistance, exponent)
                                        / Mathf.Max(1e-6f, transform.lossyScale.y);
                coeffs[i].collisionSphereDistance = float.MaxValue;
            }
            _cloth.coefficients = coeffs;
        }

        static int Nearest(Vector3[] points, Vector3 p)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < points.Length; i++)
            {
                float d = (points[i] - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        void Update()
        {
            if (!_simulating || _cloth == null) return;
            var host = SimulationHost.Instance;
            if (host == null || host.Settings == null || host.Clock == null) return;
            _cloth.enabled = !host.Settings.Paused;
            Vector3 chest = transform.position + Vector3.up * 1.3f;
            Vector3 wind = host.Settings.Physics.WindAt(chest.ToNumerics(), host.Clock.Time).ToUnity();
            _cloth.externalAcceleration = wind * windAcceleration;
            _cloth.randomAcceleration = wind * (windAcceleration * Mathf.Clamp01(host.Settings.Wind.Turbulence));
        }
    }
}
