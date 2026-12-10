using System;
using System.Collections.Generic;
using Fifini.Core.Physics;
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
    /// Optional collision capsules that follow the player's bones, as Core <see cref="CapsuleShape"/>s with surface
    /// velocities (definitions fitted to the body mesh by FiFini ▸ Player ▸ Build Player Assets). Nothing moves them
    /// by itself: whoever collides with them calls <see cref="UpdateShapes"/> when it needs them. The scene build no
    /// longer adds this component (the shirt is not simulated any more, and the ball collides with the set-piece
    /// director's own keeper/wall shapes); it is kept for a future use such as keeper-hand contacts.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BodyCapsules : MonoBehaviour
    {
        [SerializeField] Animator animator;
        [SerializeField] List<BodyCapsuleDef> capsules = new List<BodyCapsuleDef>();

        readonly List<CapsuleShape> _shapes = new List<CapsuleShape>();
        Transform[] _a, _b;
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

        /// <summary>Moves the Core shapes to the bones and sets their surface velocities (call when you need them).</summary>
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
    }
}
