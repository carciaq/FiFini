using System.Collections.Generic;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Player;
using Fifini.Runtime.Cloth;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;

namespace Fifini.Runtime.Player
{
    /// <summary>
    /// CPU linear-blend skinning of selected vertices of a skinned mesh: world = Σ wᵢ · (boneᵢ.localToWorld ·
    /// bindposeᵢ) · v. Gives the shirt cloth the position every particle would have on the animated body.
    /// </summary>
    public sealed class ShirtSkinning
    {
        readonly Vector3[] _vertices;
        readonly BoneWeight[] _weights;
        readonly Matrix4x4[] _bindposes;
        readonly Transform[] _bones;
        readonly Matrix4x4[] _skin;

        public ShirtSkinning(Mesh mesh, Transform[] bones)
        {
            _vertices = mesh.vertices;
            _weights = mesh.boneWeights;
            _bindposes = mesh.bindposes;
            _bones = bones;
            _skin = new Matrix4x4[_bindposes.Length];
        }

        public bool Valid => _bones != null && _weights != null && _weights.Length == _vertices.Length &&
                             _bindposes.Length > 0 && _bones.Length >= _bindposes.Length;

        /// <summary>Skins vertex <c>vertexIndex[k]</c> into <c>result[k]</c> (world space).</summary>
        public void Skin(int[] vertexIndex, NVector3[] result)
        {
            for (int i = 0; i < _bindposes.Length; i++)
                _skin[i] = _bones[i] != null ? _bones[i].localToWorldMatrix * _bindposes[i] : Matrix4x4.identity;
            for (int k = 0; k < vertexIndex.Length; k++)
            {
                int v = vertexIndex[k];
                var w = _weights[v];
                Vector3 p = _vertices[v];
                Vector3 r = _skin[w.boneIndex0].MultiplyPoint3x4(p) * w.weight0;
                if (w.weight1 > 0f) r += _skin[w.boneIndex1].MultiplyPoint3x4(p) * w.weight1;
                if (w.weight2 > 0f) r += _skin[w.boneIndex2].MultiplyPoint3x4(p) * w.weight2;
                if (w.weight3 > 0f) r += _skin[w.boneIndex3].MultiplyPoint3x4(p) * w.weight3;
                float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                if (sum > 1e-5f && Mathf.Abs(sum - 1f) > 1e-4f) r /= sum;
                result[k] = new NVector3(r.x, r.y, r.z);
            }
        }
    }

    /// <summary>
    /// The player's shirt simulated with our mass-spring cloth (<see cref="ClothSystem"/>, SimSettings.Shirt preset):
    /// <list type="bullet">
    /// <item>Particles = the generated shirt mesh's vertices (UV seams welded, <see cref="ShirtClothTopology"/>).</item>
    /// <item>Every step the shirt mesh is skinned on the CPU to the bones of that same step
    /// (<see cref="ShirtSkinning"/>); particles with max distance ≈ 0 (collar, shoulders) are pinned there, the others
    /// are kept within their max distance (<see cref="ShirtMaxDistance"/>: a few mm over the chest, ~5 cm at the hem,
    /// ~3.5 cm at the cuffs) after each solver step.</item>
    /// <item>Collides with the <see cref="BodyCapsules"/> (chest, spine, arms); wind and the body's motion make the
    /// ripples (aerodynamic drag/lift per triangle in the solver).</item>
    /// </list>
    /// The stiffness parameter per vertex (0 held … 1 free) is stored in the shirt mesh's UV2.x by the editor tools.
    /// </summary>
    public sealed class PlayerShirtCloth : ClothComponent
    {
        [SerializeField] PlayerCharacter character;
        [Tooltip("Generated skinned shirt (its mesh and bones are the source; it may be hidden).")]
        [SerializeField] SkinnedMeshRenderer skinnedShirt;
        [SerializeField] BodyCapsules capsules;

        [Header("Max distance from the skinned shirt")]
        [Tooltip("At the hem (stiffness 1), m.")]
        [SerializeField] float torsoMaxDistance = 0.05f;
        [Tooltip("At the cuffs (stiffness 1), m.")]
        [SerializeField] float sleeveMaxDistance = 0.035f;
        [Tooltip("Max distance = max × stiffness^exponent.")]
        [SerializeField] float exponent = 1.5f;
        [Tooltip("How much of each max-distance correction becomes velocity (0 = none, 1 = all).")]
        [SerializeField] [Range(0f, 1f)] float velocityKeep = 0.3f;

        ShirtClothTopology _topology;
        ShirtSkinning _skinning;
        NVector3[] _targets;
        float[] _maxDistance;
        int[] _particleVertex;
        bool _snap = true;
        ClothSystem _hooked;
        int _probe = -1;
        NVector3 _probeLast;

        public ShirtClothTopology Topology => _topology;
        public Mesh SourceMesh => skinnedShirt != null ? skinnedShirt.sharedMesh : null;
        public SkinnedMeshRenderer SkinnedShirt => skinnedShirt;

        /// <summary>Scene-build setup.</summary>
        public void Configure(PlayerCharacter owner, SkinnedMeshRenderer source, BodyCapsules colliders, string id)
        {
            character = owner;
            skinnedShirt = source;
            capsules = colliders;
            pinsFollowTransform = false;
            Setup(ClothPresetSlot.Shirt, id);
        }

        protected override void OnEnable()
        {
            preset = ClothPresetSlot.Shirt;
            pinsFollowTransform = false;
            _snap = true;
            base.OnEnable();
        }

        /// <summary>Stage D: the shirt's particles come from the skinned mesh; only its iterations follow the quality.</summary>
        protected override bool ResolutionFollowsQuality => false;

        protected override ClothSystem CreateCloth(ClothSettings settings, PhysicsEnvironment environment)
        {
            var mesh = SourceMesh;
            if (mesh == null || skinnedShirt.bones == null || skinnedShirt.bones.Length == 0) return null;
            if (!mesh.isReadable)
            {
                Debug.LogWarning($"[FiFini] {mesh.name} is not readable; the shirt cloth needs its vertices.", this);
                return null;
            }

            // Rest shape: the shirt as modelled (bind pose), placed where the character stands now (metres).
            Matrix4x4 meshToWorld = skinnedShirt.transform.localToWorldMatrix;
            var verts = mesh.vertices;
            var world = new NVector3[verts.Length];
            for (int v = 0; v < verts.Length; v++) world[v] = meshToWorld.MultiplyPoint3x4(verts[v]).ToNumerics();
            var uvList = new List<Vector2>();
            mesh.GetUVs(0, uvList);
            var uv = new System.Numerics.Vector2[verts.Length];
            for (int v = 0; v < uv.Length && v < uvList.Count; v++) uv[v] = new System.Numerics.Vector2(uvList[v].x, uvList[v].y);
            _topology = ShirtClothTopology.Build(world, mesh.triangles, uv);

            // ClothComponent expects its own local space (it moves the cloth to world with the transform).
            Matrix4x4 toLocal = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one).inverse;
            var clothMesh = _topology.Mesh;
            for (int k = 0; k < clothMesh.Positions.Length; k++)
                clothMesh.Positions[k] = toLocal.MultiplyPoint3x4(clothMesh.Positions[k].ToUnity()).ToNumerics();

            var cloth = new ClothSystem(ReplayId, clothMesh, settings, environment);

            // Max distance per particle from the stiffness stored in UV2.x; parts in UV2.y (0 torso, 1–2 sleeves).
            var uv2 = new List<Vector2>();
            mesh.GetUVs(1, uv2);
            int n = cloth.ParticleCount;
            _particleVertex = _topology.VertexOfParticle;
            _maxDistance = new float[n];
            _targets = new NVector3[n];
            for (int k = 0; k < n; k++)
            {
                int v = _particleVertex[k];
                float stiffness = v < uv2.Count ? uv2[v].x : 1f;
                bool sleeve = v < uv2.Count && uv2[v].y > 0.5f;
                _maxDistance[k] = ShirtMaxDistance.FromStiffness(stiffness, sleeve ? sleeveMaxDistance : torsoMaxDistance, exponent);
                if (_maxDistance[k] < ShirtMaxDistance.PinThreshold) cloth.Pin(k);
            }

            _skinning = new ShirtSkinning(mesh, skinnedShirt.bones);
            if (capsules != null) cloth.Colliders.AddRange(capsules.Shapes);
            if (_hooked != null) _hooked.Stepped -= OnClothStepped;
            cloth.Stepped += OnClothStepped;
            _hooked = cloth;
            _snap = true;
            return cloth;
        }

        protected override void BeforeStep(float dt, float time)
        {
            if (character != null) character.AdvanceTo(time + dt);
            if (capsules != null) capsules.UpdateShapes(dt);
            var cloth = Cloth;
            if (cloth == null || _skinning == null || !_skinning.Valid) return;
            _skinning.Skin(_particleVertex, _targets);
            for (int k = 0; k < _targets.Length; k++)
                if (cloth.IsPinned(k)) cloth.SetPinTarget(k, _targets[k]);
            // A jump of more than half a metre in one step is a teleport (reset, replay): snap instead of flying.
            if (_probe < 0 || _probe >= _targets.Length) { _probe = 0; _probeLast = _targets[0]; }
            if (NVector3.DistanceSquared(_targets[_probe], _probeLast) > 0.25f) _snap = true;
            _probeLast = _targets[_probe];
            if (_snap)
            {
                // First step (or after a teleport): start on the body instead of flying there.
                _snap = false;
                for (int k = 0; k < _targets.Length; k++)
                {
                    cloth.Positions[k] = _targets[k];
                    cloth.PreviousPositions[k] = _targets[k];
                }
            }
        }

        void OnClothStepped(float dt)
        {
            var cloth = Cloth;
            if (cloth == null || _targets == null) return;
            ShirtMaxDistance.Project(cloth.Positions, cloth.PreviousPositions, _targets, _maxDistance, velocityKeep);
        }

        /// <summary>Puts every particle back on the skinned shirt at the next step (after teleporting the player).</summary>
        public void SnapToBody() => _snap = true;
    }
}
