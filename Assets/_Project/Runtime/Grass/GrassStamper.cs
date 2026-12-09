using System.Collections.Generic;
using UnityEngine;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// Marks an object (ball, foot bone) that flattens the grass: a sphere of <see cref="radius"/> centred on the
    /// transform. Other workstreams add this component in their own scene steps (e.g. C1 on the feet);
    /// <see cref="GrassSystem"/> reads every enabled stamper each frame (up to 8, nearest to the camera first).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GrassStamper : MonoBehaviour
    {
        [Tooltip("Radius of the sphere that touches the grass, m (ball ≈ 0.11, foot ≈ 0.06).")]
        public float radius = 0.11f;

        static readonly List<GrassStamper> _active = new List<GrassStamper>();
        public static IReadOnlyList<GrassStamper> Active => _active;

        void OnEnable() { if (!_active.Contains(this)) _active.Add(this); }
        void OnDisable() => _active.Remove(this);
    }
}
