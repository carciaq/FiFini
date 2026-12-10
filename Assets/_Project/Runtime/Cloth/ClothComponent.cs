using System;
using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Settings;
using Fifini.Core.Time;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;
using NMatrix = System.Numerics.Matrix4x4;

namespace Fifini.Runtime.Cloth
{
    /// <summary>Which <see cref="SimSettings"/> cloth preset a component reads every step.</summary>
    public enum ClothPresetSlot { Flag, Net }

    /// <summary>
    /// Owns a Core <see cref="ClothSystem"/> and steps it through the <see cref="SimulationHost"/> clock.
    /// Subclasses build the cloth in the component's local space (<see cref="CreateCloth"/>); the base class moves it
    /// to world space, registers it for stepping and replay, and every step assigns the current preset from
    /// <see cref="SimSettings"/> (Flag / Net) and the shared <see cref="PhysicsEnvironment"/>, so UI changes
    /// apply immediately. Pinned particles follow the transform when it moves.
    ///
    /// In edit mode the cloth is built (not simulated) so the rest shape shows in the Scene view.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public abstract class ClothComponent : MonoBehaviour, ISimulated
    {
        [Tooltip("SimSettings preset this cloth reads every step.")]
        [SerializeField] protected ClothPresetSlot preset = ClothPresetSlot.Flag;

        [Tooltip("Optional: values copied into the SimSettings preset when play mode starts (the UI can change them later).")]
        [SerializeField] protected ClothPresetAsset presetAsset;

        [Tooltip("Pinned particles follow this transform when it moves.")]
        [SerializeField] protected bool pinsFollowTransform = true;

        [Tooltip("Unique id for the replay recorder.")]
        [SerializeField] protected string replayId = "cloth";

        [Tooltip("Let the cloth sleep (skip its simulation) while it is at rest and nothing near it moves. It wakes " +
                 "before a ball reaches it, when its pins move or when the wind changes (ClothSystem.AllowSleep).")]
        [SerializeField] protected bool allowSleep = true;

        /// <summary>Sleeping on/off for this cloth (applied to <see cref="Cloth"/> immediately and on every rebuild).</summary>
        public bool AllowSleep
        {
            get => allowSleep;
            set { allowSleep = value; if (Cloth != null) Cloth.AllowSleep = value; }
        }

        public ClothSystem Cloth { get; private set; }
        public ClothPresetSlot Preset => preset;
        public string ReplayId => replayId;

        /// <summary>Raised whenever the cloth is (re)built; renderers and overlays rebuild their buffers.</summary>
        public event Action<ClothSystem> ClothCreated;

        SimulationHost _host;
        bool _registered;
        bool _presetApplied;
        bool _scaleWarned;
        Vector3[] _pinLocal;
        Matrix4x4 _lastMatrix;

        /// <summary>Quality level the cloth was built with (Stage D: grid resolution follows SimSettings.Quality).</summary>
        SimQuality _builtQuality = SimQuality.High;

        /// <summary>The preset of the quality level the cloth is built with; subclasses scale their resolution by it.</summary>
        protected SimQualityPreset Quality => SimQualityPreset.Shared(_builtQuality);

        /// <summary>Builds the cloth in the component's local space (metres, Y up).</summary>
        protected abstract ClothSystem CreateCloth(ClothSettings settings, PhysicsEnvironment environment);

        /// <summary>Called on every rebuild: subclasses tune the sleep thresholds (see ClothSystem.AllowSleep).</summary>
        protected virtual void ConfigureSleep(ClothSystem cloth) { }

        /// <summary>Called before every simulation step (move colliders, etc.).</summary>
        protected virtual void BeforeStep(float dt, float time) { }

        /// <summary>Called after the cloth was built and registered (play mode only).</summary>
        protected virtual void OnClothReady() { }

        protected virtual void OnEnable()
        {
            _host = Application.isPlaying ? SimulationHost.Find() : null;
            _presetApplied = false;
            TryApplyPresetAsset();

            Rebuild();

            if (!Application.isPlaying) return;
            if (_host == null)
            {
                Debug.LogWarning($"[FiFini] {name}: no SimulationHost in the scene; the cloth will not move.", this);
                return;
            }
            if (_host.Clock == null) return; // host not awake yet: Start registers
            Register();
        }

        protected virtual void Start()
        {
            if (!Application.isPlaying) return;
            TryApplyPresetAsset(); // the host may not have been awake in OnEnable
            if (!_registered && _host != null && _host.Clock != null) Register();
        }

        protected virtual void OnDisable() => Unregister();

        void Unregister()
        {
            if (_registered && _host != null)
            {
                _host.Unregister(this, Cloth);
                _host.Advanced -= OnHostAdvanced;
            }
            _registered = false;
        }

        void TryApplyPresetAsset()
        {
            if (_presetApplied || presetAsset == null || _host == null || _host.Settings == null) return;
            presetAsset.ApplyTo(Slot(_host.Settings));
            _presetApplied = true;
        }

        /// <summary>
        /// Position and rotation of the transform without scale: the cloth keeps its rest lengths in metres. The mesh is
        /// still written in local space, so a scaled parent only affects where it is drawn, not the simulation.
        /// </summary>
        Matrix4x4 RigidMatrix()
        {
            Vector3 scale = transform.lossyScale;
            if (!_scaleWarned && (Mathf.Abs(scale.x - 1f) > 1e-3f || Mathf.Abs(scale.y - 1f) > 1e-3f || Mathf.Abs(scale.z - 1f) > 1e-3f))
            {
                _scaleWarned = true;
                Debug.LogWarning($"[FiFini] {name}: cloth transforms should have scale 1 (got {scale}); the scale is ignored " +
                                 "by the simulation. Change the cloth's size parameters instead.", this);
            }
            return Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
        }

        void Register()
        {
            _host.Register(this, Cloth);
            _host.Advanced += OnHostAdvanced;
            _registered = true;
            OnClothReady();
        }

        /// <summary>Sets the preset slot, replay id and optional preset asset (used by scene build steps).</summary>
        public void Setup(ClothPresetSlot slot, string id, ClothPresetAsset asset = null)
        {
            preset = slot;
            replayId = string.IsNullOrEmpty(id) ? replayId : id;
            presetAsset = asset;
            if (isActiveAndEnabled) Rebuild();
        }

        /// <summary>Rebuilds the cloth from the current parameters (rest pose).</summary>
        public void Rebuild()
        {
            bool wasRegistered = _registered;
            if (wasRegistered) Unregister();

            var settings = CurrentSettings();
            if (_host != null && _host.Settings != null && Application.isPlaying) _builtQuality = _host.Settings.Quality;
            var env = _host != null && _host.Settings != null ? _host.Settings.Physics : new PhysicsEnvironment();
            var cloth = CreateCloth(settings, env);
            if (cloth == null) return;
            cloth.RecomputeNormalsEachStep = false; // once per rendered frame (OnHostAdvanced / ClothMeshRenderer)
            cloth.AllowSleep = allowSleep && Application.isPlaying;
            ConfigureSleep(cloth);
            Matrix4x4 m = RigidMatrix();
            cloth.ApplyRigidTransform(ToNumerics(m));
            Cloth = cloth;
            _lastMatrix = m;

            _pinLocal = new Vector3[cloth.ParticleCount];
            Matrix4x4 inv = m.inverse;
            for (int k = 0; k < cloth.ParticleCount; k++)
                if (cloth.IsPinned(k)) _pinLocal[k] = inv.MultiplyPoint3x4(cloth.PinTargets[k].ToUnity());

            ClothCreated?.Invoke(cloth);
            if (wasRegistered && _host != null) Register();
        }

        /// <summary>Puts the cloth back in its rest pose.</summary>
        public void ResetCloth() => Cloth?.ResetToRest();

        public void Step(float dt, float time)
        {
            var cloth = Cloth;
            if (cloth == null) return;
            var settings = _host != null ? _host.Settings : null;
            if (settings != null)
            {
                cloth.Settings = Slot(settings);
                cloth.Environment = settings.Physics;
                // Stage D: the quality preset scales the solver iterations (the user's preset value is kept).
                var q = SimQualityPreset.Shared(settings.Quality);
                cloth.IterationScale = q.ClothIterationScale;
            }
            if (pinsFollowTransform) FollowTransform();
            BeforeStep(dt, time);
            cloth.Step(dt, time);
        }

        // Normals once per rendered frame, and only if a step actually moved the cloth (not while it sleeps).
        void OnHostAdvanced(int steps)
        {
            if (steps > 0) Cloth?.EnsureNormals();
        }

        void FollowTransform()
        {
            Matrix4x4 m = RigidMatrix();
            if (m == _lastMatrix) return;
            _lastMatrix = m;
            var cloth = Cloth;
            for (int k = 0; k < cloth.ParticleCount; k++)
                if (cloth.IsPinned(k)) cloth.SetPinTarget(k, m.MultiplyPoint3x4(_pinLocal[k]).ToNumerics());
        }

        protected ClothSettings CurrentSettings()
        {
            if (_host != null && _host.Settings != null) return Slot(_host.Settings);
            return presetAsset != null ? presetAsset.ToSettings() : DefaultPreset();
        }

        ClothSettings DefaultPreset()
        {
            switch (preset)
            {
                case ClothPresetSlot.Net: return ClothPresets.GoalNet();
                default: return ClothPresets.NylonFlag();
            }
        }

        ClothSettings Slot(SimSettings s)
        {
            switch (preset)
            {
                case ClothPresetSlot.Net: return s.Net;
                default: return s.Flag;
            }
        }

        /// <summary>The cloth's world-space bounds in its rest pose (for gizmos and cameras).</summary>
        public Bounds RestBounds()
        {
            var b = new Bounds(transform.position, Vector3.zero);
            if (Cloth == null) return b;
            b = new Bounds(Cloth.RestPositions[0].ToUnity(), Vector3.zero);
            foreach (var p in Cloth.RestPositions) b.Encapsulate(p.ToUnity());
            return b;
        }

        static NMatrix ToNumerics(Matrix4x4 m)
        {
            // Unity matrices are column-vector (M · p); System.Numerics uses row vectors (p · M): transpose.
            return new NMatrix(m.m00, m.m10, m.m20, m.m30,
                               m.m01, m.m11, m.m21, m.m31,
                               m.m02, m.m12, m.m22, m.m32,
                               m.m03, m.m13, m.m23, m.m33);
        }

        bool _rebuildRequested;

        // Rebuilding inside OnValidate would touch meshes during serialization; defer it to the next Update.
        protected virtual void OnValidate() => _rebuildRequested = true;

        protected virtual void Update()
        {
            if (Application.isPlaying && QualityResolutionChanged()) _rebuildRequested = true;
            if (!_rebuildRequested) return;
            _rebuildRequested = false;
            if (isActiveAndEnabled) Rebuild();
        }

        /// <summary>Override to false for cloth whose resolution does not depend on the quality.</summary>
        protected virtual bool ResolutionFollowsQuality => true;

        /// <summary>
        /// Stage D: the quality changed since the cloth was built, so rebuild it at the new resolution (the cloth always
        /// simulates live; the replay controller was removed on scoreHero).
        /// </summary>
        bool QualityResolutionChanged()
        {
            if (!ResolutionFollowsQuality || _host == null || _host.Settings == null || Cloth == null) return false;
            return _host.Settings.Quality != _builtQuality;
        }
    }
}
