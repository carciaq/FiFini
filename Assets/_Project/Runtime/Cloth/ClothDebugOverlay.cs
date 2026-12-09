using Fifini.Core.Cloth;
using Fifini.Core.Physics;
using Fifini.Core.Settings;
using UnityEngine;

namespace Fifini.Runtime.Cloth
{
    /// <summary>
    /// Debug views of a cloth through <see cref="DebugLines"/>, driven by <see cref="SimSettings.Overlays"/>:
    /// <list type="bullet">
    /// <item><see cref="DebugOverlays.Springs"/>: springs coloured by type (structural cyan, shear yellow, bend magenta),
    /// tinted red when stretched and blue when compressed (full tint at ±<see cref="strainForFullTint"/>).</item>
    /// <item><see cref="DebugOverlays.PinnedParticles"/>: a small cross on every pinned particle.</item>
    /// <item><see cref="DebugOverlays.Normals"/>: vertex normals.</item>
    /// <item><see cref="DebugOverlays.Colliders"/>: the cloth's capsule and sphere colliders.</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClothDebugOverlay : MonoBehaviour
    {
        [SerializeField] ClothComponent source;
        [SerializeField] float strainForFullTint = 0.15f;
        [SerializeField] float normalLength = 0.06f;
        [SerializeField] float pinSize = 0.02f;
        [Tooltip("Draw bend springs too (dense on big cloths).")]
        [SerializeField] bool showBendSprings = true;

        static readonly Color Structural = new Color(0.2f, 0.9f, 1f);
        static readonly Color Shear = new Color(1f, 0.85f, 0.2f);
        static readonly Color Bend = new Color(0.9f, 0.3f, 1f);
        static readonly Color Stretched = new Color(1f, 0.1f, 0.05f);
        static readonly Color Compressed = new Color(0.1f, 0.3f, 1f);
        static readonly Color Pin = new Color(1f, 0.25f, 0.25f);
        static readonly Color NormalColor = new Color(0.3f, 1f, 0.4f);
        static readonly Color ColliderColor = new Color(1f, 0.6f, 0.1f);

        void OnEnable()
        {
            if (source == null) source = GetComponent<ClothComponent>();
        }

        public ClothComponent Source { get => source; set => source = value; }

        void LateUpdate()
        {
            var host = SimulationHost.Instance;
            if (host == null || host.Settings == null || source == null) return;
            var cloth = source.Cloth;
            if (cloth == null) return;
            var s = host.Settings;
            if (s.Has(DebugOverlays.Springs)) DrawSprings(cloth);
            if (s.Has(DebugOverlays.PinnedParticles)) DrawPins(cloth);
            if (s.Has(DebugOverlays.Normals)) DrawNormals(cloth);
            if (s.Has(DebugOverlays.Colliders)) DrawColliders(cloth);
        }

        void DrawSprings(ClothSystem cloth)
        {
            var springs = cloth.Springs;
            var pos = cloth.Positions;
            float inv = 1f / Mathf.Max(1e-4f, strainForFullTint);
            for (int i = 0; i < springs.Count; i++)
            {
                var sp = springs[i];
                if (sp.Type == SpringType.Bend && !showBendSprings) continue;
                Color baseColor = sp.Type == SpringType.Structural ? Structural : sp.Type == SpringType.Shear ? Shear : Bend;
                float strain = cloth.Strain(sp);
                Color c = strain >= 0f
                    ? Color.Lerp(baseColor, Stretched, Mathf.Clamp01(strain * inv))
                    : Color.Lerp(baseColor, Compressed, Mathf.Clamp01(-strain * inv));
                DebugLines.Line(pos[sp.A].ToUnity(), pos[sp.B].ToUnity(), c);
            }
        }

        void DrawPins(ClothSystem cloth)
        {
            var pos = cloth.Positions;
            float h = pinSize;
            for (int k = 0; k < cloth.ParticleCount; k++)
            {
                if (!cloth.IsPinned(k)) continue;
                Vector3 p = pos[k].ToUnity();
                DebugLines.Line(p - new Vector3(h, 0, 0), p + new Vector3(h, 0, 0), Pin);
                DebugLines.Line(p - new Vector3(0, h, 0), p + new Vector3(0, h, 0), Pin);
                DebugLines.Line(p - new Vector3(0, 0, h), p + new Vector3(0, 0, h), Pin);
            }
        }

        void DrawNormals(ClothSystem cloth)
        {
            var pos = cloth.Positions;
            var nrm = cloth.Normals;
            for (int k = 0; k < cloth.ParticleCount; k++)
            {
                Vector3 p = pos[k].ToUnity();
                DebugLines.Line(p, p + nrm[k].ToUnity() * normalLength, NormalColor);
            }
        }

        void DrawColliders(ClothSystem cloth)
        {
            foreach (var shape in cloth.Colliders)
            {
                switch (shape)
                {
                    case SphereShape sphere:
                        Vector3 c = sphere.Center.ToUnity();
                        DebugLines.Circle(c, Vector3.up, sphere.Radius, ColliderColor);
                        DebugLines.Circle(c, Vector3.right, sphere.Radius, ColliderColor);
                        DebugLines.Circle(c, Vector3.forward, sphere.Radius, ColliderColor);
                        break;
                    case CapsuleShape capsule:
                        Vector3 a = capsule.A.ToUnity(), b = capsule.B.ToUnity();
                        Vector3 axis = (b - a).sqrMagnitude > 1e-8f ? (b - a).normalized : Vector3.up;
                        DebugLines.Circle(a, axis, capsule.Radius, ColliderColor, 12);
                        DebugLines.Circle(b, axis, capsule.Radius, ColliderColor, 12);
                        Vector3 side = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.95f ? Vector3.up : Vector3.right).normalized * capsule.Radius;
                        DebugLines.Line(a + side, b + side, ColliderColor);
                        DebugLines.Line(a - side, b - side, ColliderColor);
                        break;
                }
            }
        }
    }
}
