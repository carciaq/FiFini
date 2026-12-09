using System;
using System.Collections.Generic;
using Fifini.Core.SetPieces;
using Fifini.Core.Time;
using Fifini.Runtime.Shading;
using UnityEngine;

namespace Fifini.Runtime.SetPieces
{
    /// <summary>
    /// Shared part of C2's capsule placeholders: a 1.8 m capsule body, a pose evaluated on simulated time in
    /// <see cref="Step"/> (registered with the <see cref="SimulationHost"/> clock), applied to the transform in
    /// LateUpdate, and recorded for the replay (position + rotation).
    /// </summary>
    public abstract class MannequinBase : MonoBehaviour, ISimulated, IReplayable, IPlaceholderActor
    {
        [SerializeField] Material bodyMaterial;
        [SerializeField] Color bodyColor = new Color(0.8f, 0.2f, 0.2f);
        [SerializeField] float height = 1.8f;
        [SerializeField] float radius = 0.25f;

        protected Vector3 PosePosition;
        protected Quaternion PoseRotation = Quaternion.identity;
        SimulationHost _host;
        bool _registered;
        Transform _body;

        public Material BodyMaterial { get => bodyMaterial; set => bodyMaterial = value; }
        public Color BodyColor { get => bodyColor; set => bodyColor = value; }
        public float Height => height;

        public abstract string ReplayId { get; }
        public int StateSize => 7;

        protected float SimTime => _host != null && _host.Clock != null ? _host.Clock.Time : 0f;

        protected virtual void Awake()
        {
            PosePosition = transform.position;
            PoseRotation = transform.rotation;
            EnsureBody();
        }

        protected virtual void OnEnable() => TryRegister();

        protected virtual void OnDisable()
        {
            if (_registered && _host != null) _host.Unregister(this, this);
            _registered = false;
        }

        protected virtual void Update()
        {
            if (!_registered) TryRegister();
        }

        void TryRegister()
        {
            if (_registered) return;
            _host = SimulationHost.Find();
            if (_host == null || _host.Clock == null) return;
            _host.Register(this, this);
            _registered = true;
        }

        void LateUpdate() => transform.SetPositionAndRotation(PosePosition, PoseRotation);

        /// <summary>Evaluates the pose for simulated <paramref name="time"/>.</summary>
        public abstract void Step(float dt, float time);

        /// <summary>Creates the capsule body (child "Body") if the scene build step did not.</summary>
        void EnsureBody()
        {
            _body = transform.Find("Body");
            if (_body != null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "Body";
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _body = go.transform;
            _body.SetParent(transform, false);
            ConfigureBody(_body, bodyMaterial, bodyColor, height, radius);
        }

        /// <summary>Sizes a Unity capsule primitive (2 m tall, radius 0.5) to a body standing on the parent's origin.</summary>
        public static void ConfigureBody(Transform body, Material material, Color color, float height, float radius)
        {
            body.localPosition = new Vector3(0f, height * 0.5f, 0f);
            body.localRotation = Quaternion.identity;
            body.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
            var r = body.GetComponent<MeshRenderer>();
            if (r == null) return;
            if (material == null) material = CreateMaterial(color);
            if (material != null) r.sharedMaterial = material;
        }

        /// <summary>A Fifini/Shaded material (follows the shading modes), else URP Lit.</summary>
        public static Material CreateMaterial(Color color)
        {
            var m = FifiniShadedMaterials.Create(null, color, 0.3f);
            if (m != null) return m;
            var lit = Shader.Find(FifiniShadedMaterials.UrpLitShaderName);
            if (lit == null) return null;
            m = new Material(lit) { name = "Mannequin" };
            m.SetColor("_BaseColor", color);
            return m;
        }

        public void WriteState(Span<float> d)
        {
            d[0] = PosePosition.x; d[1] = PosePosition.y; d[2] = PosePosition.z;
            d[3] = PoseRotation.x; d[4] = PoseRotation.y; d[5] = PoseRotation.z; d[6] = PoseRotation.w;
        }

        public void ReadState(ReadOnlySpan<float> d)
        {
            PosePosition = new Vector3(d[0], d[1], d[2]);
            var q = new Quaternion(d[3], d[4], d[5], d[6]);
            float len = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (len > 1e-4f) PoseRotation = new Quaternion(q.x / len, q.y / len, q.z / len, q.w / len);
        }

        protected static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }
}
