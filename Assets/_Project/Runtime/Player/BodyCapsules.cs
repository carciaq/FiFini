using System;
using System.Collections.Generic;
using Fifini.Core.Physics;
using Fifini.Core.Settings;
using UnityEngine;

namespace Fifini.Runtime.Player
{
    /// <summary>A capsule between two points attached to bones (offsets in each bone's local space).</summary>
    [Serializable]
    public struct BodyCapsuleDef
    {
        public string name;
        public HumanBodyBones boneA;
        public Vector3 localA;
        public HumanBodyBones boneB;
        public Vector3 localB;
        [Tooltip("m")] public float radius;
    }

    /// <summary>
    /// Collision capsules that follow the player's bones (chest, spine, upper and lower arms) for the shirt cloth:
    /// Core <see cref="CapsuleShape"/>s for our solver (with surface velocities) and, on request, Unity
    /// <see cref="CapsuleCollider"/>s for the Unity Cloth comparison. Sizes are fitted to the body mesh by the editor
    /// tools (FiFini ▸ Player ▸ Build Player Assets). Drawn with the Colliders overlay.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BodyCapsules : MonoBehaviour
    {
        [SerializeField] Animator animator;
        [SerializeField] List<BodyCapsuleDef> capsules = new List<BodyCapsuleDef>();

        static readonly Color OverlayColor = new Color(0.2f, 1f, 0.6f);

        readonly List<CapsuleShape> _shapes = new List<CapsuleShape>();
        Transform[] _a, _b;
        CapsuleCollider[] _colliders;
        Transform _colliderRoot;
        float _lastUpdate = float.NaN;

        public IReadOnlyList<CapsuleShape> Shapes
        {
            get
            {
                if (_shapes.Count != capsules.Count) Resolve();
                return _shapes;
            }
        }

        public List<BodyCapsuleDef> Definitions => capsules;

        public void SetDefinitions(Animator owner, IEnumerable<BodyCapsuleDef> defs)
        {
            animator = owner;
            capsules = new List<BodyCapsuleDef>(defs);
            Resolve();
        }

        void Awake() => Resolve();

        void Resolve()
        {
            if (animator == null) animator = GetComponentInParent<Animator>();
            _shapes.Clear();
            int n = capsules.Count;
            _a = new Transform[n];
            _b = new Transform[n];
            for (int i = 0; i < n; i++)
            {
                var d = capsules[i];
                _a[i] = Bone(d.boneA);
                _b[i] = Bone(d.boneB);
                _shapes.Add(new CapsuleShape { Radius = d.radius, Friction = 0.3f });
            }
            _lastUpdate = float.NaN;
            UpdateShapes(0f);
        }

        Transform Bone(HumanBodyBones b)
        {
            if (animator == null || !animator.isHuman || b == HumanBodyBones.LastBone) return null;
            return animator.GetBoneTransform(b);
        }

        /// <summary>World endpoints of capsule <paramref name="i"/>.</summary>
        public void Endpoints(int i, out Vector3 a, out Vector3 b)
        {
            var d = capsules[i];
            a = _a[i] != null ? _a[i].TransformPoint(Unscale(_a[i], d.localA)) : transform.position;
            b = _b[i] != null ? _b[i].TransformPoint(Unscale(_b[i], d.localB)) : a;
        }

        // Offsets are stored in metres in the bone's rotation frame; undo any bone scale (FBX unit conversion).
        static Vector3 Unscale(Transform t, Vector3 local)
        {
            Vector3 s = t.lossyScale;
            return new Vector3(local.x / Mathf.Max(1e-6f, Mathf.Abs(s.x)), local.y / Mathf.Max(1e-6f, Mathf.Abs(s.y)),
                               local.z / Mathf.Max(1e-6f, Mathf.Abs(s.z)));
        }

        /// <summary>Moves the Core shapes to the bones and sets their surface velocities. Call once per step.</summary>
        public void UpdateShapes(float dt)
        {
            if (_a == null || _a.Length != capsules.Count) { Resolve(); return; }
            for (int i = 0; i < _shapes.Count; i++)
            {
                Endpoints(i, out var a, out var b);
                var s = _shapes[i];
                var na = a.ToNumerics();
                var nb = b.ToNumerics();
                if (dt > 0f && !float.IsNaN(_lastUpdate))
                {
                    s.VelocityA = (na - s.A) / dt;
                    s.VelocityB = (nb - s.B) / dt;
                }
                else
                {
                    s.VelocityA = System.Numerics.Vector3.Zero;
                    s.VelocityB = System.Numerics.Vector3.Zero;
                }
                s.A = na;
                s.B = nb;
                s.Radius = capsules[i].radius;
            }
            _lastUpdate = dt;
        }

        /// <summary>Unity colliders matching the capsules (created once, kept in sync every frame).</summary>
        public CapsuleCollider[] EnsureUnityColliders()
        {
            if (_colliders != null && _colliders.Length == capsules.Count) return _colliders;
            if (_colliderRoot == null)
            {
                var root = new GameObject("Cloth colliders (Unity Cloth)");
                root.transform.SetParent(transform, false);
                _colliderRoot = root.transform;
            }
            _colliders = new CapsuleCollider[capsules.Count];
            for (int i = 0; i < capsules.Count; i++)
            {
                var go = new GameObject(string.IsNullOrEmpty(capsules[i].name) ? $"Capsule {i}" : capsules[i].name);
                go.transform.SetParent(_colliderRoot, false);
                var c = go.AddComponent<CapsuleCollider>();
                c.direction = 1;
                _colliders[i] = c;
            }
            SyncUnityColliders();
            return _colliders;
        }

        void SyncUnityColliders()
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++)
            {
                var c = _colliders[i];
                if (c == null) continue;
                Endpoints(i, out var a, out var b);
                Vector3 axis = b - a;
                var t = c.transform;
                t.SetPositionAndRotation(0.5f * (a + b),
                    axis.sqrMagnitude > 1e-8f ? Quaternion.FromToRotation(Vector3.up, axis) : Quaternion.identity);
                float scale = Mathf.Max(1e-6f, t.lossyScale.y);
                float r = capsules[i].radius;
                c.radius = r / scale;
                c.height = (axis.magnitude + 2f * r) / scale;
                c.center = Vector3.zero;
            }
        }

        void LateUpdate()
        {
            SyncUnityColliders();
            var host = SimulationHost.Instance;
            if (host == null || host.Settings == null || !host.Settings.Has(DebugOverlays.Colliders)) return;
            for (int i = 0; i < capsules.Count; i++)
            {
                Endpoints(i, out var a, out var b);
                DrawCapsule(a, b, capsules[i].radius);
            }
        }

        static void DrawCapsule(Vector3 a, Vector3 b, float r)
        {
            Vector3 axis = b - a;
            Vector3 dir = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.up;
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.95f ? Vector3.up : Vector3.right).normalized * r;
            Vector3 side2 = Vector3.Cross(dir, side);
            DebugLines.Line(a + side, b + side, OverlayColor);
            DebugLines.Line(a - side, b - side, OverlayColor);
            DebugLines.Line(a + side2, b + side2, OverlayColor);
            DebugLines.Line(a - side2, b - side2, OverlayColor);
            DebugLines.Circle(a, dir, r, OverlayColor, 12);
            DebugLines.Circle(b, dir, r, OverlayColor, 12);
        }
    }
}
