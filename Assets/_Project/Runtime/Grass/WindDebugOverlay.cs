using Fifini.Core.Settings;
using UnityEngine;

namespace Fifini.Runtime.Grass
{
    /// <summary>
    /// Draws wind arrows on a grid over the grass when <see cref="DebugOverlays.WindVectors"/> is on.
    /// Samples the CPU field (<c>SimSettings.Physics.WindAt</c>): the grass bends with the GPU copy of the same field.
    /// </summary>
    public sealed class WindDebugOverlay : MonoBehaviour
    {
        public float spacing = 4f;
        public float height = 0.5f;
        [Tooltip("Arrow length per m/s.")] public float scale = 0.25f;
        public float radius = 24f;
        public Color color = new Color(0.3f, 0.8f, 1f);

        void Update()
        {
            var host = SimulationHost.Instance;
            if (host == null || !host.Settings.Has(DebugOverlays.WindVectors)) return;
            Camera cam = Camera.main;
            Vector3 c = cam != null ? cam.transform.position + cam.transform.forward * radius : Vector3.zero;
            float t = host.Clock.Time;
            float s = Mathf.Max(0.5f, spacing);
            float x0 = Mathf.Round((c.x - radius) / s) * s, z0 = Mathf.Round((c.z - radius) / s) * s;
            for (float x = x0; x <= c.x + radius; x += s)
            for (float z = z0; z <= c.z + radius; z += s)
            {
                var p = new Vector3(x, height, z);
                Vector3 w = host.Settings.Physics.WindAt(p.ToNumerics(), t).ToUnity();
                DebugLines.Arrow(p, w * scale, color);
            }
        }
    }
}
