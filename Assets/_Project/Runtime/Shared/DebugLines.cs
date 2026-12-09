using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.Runtime
{
    /// <summary>
    /// Immediate-mode line drawing for debug overlays (springs, forces, trajectories, colliders) that works in
    /// the Game view and in builds with URP. Call <see cref="Line"/> any time during a frame; lines are drawn
    /// after each camera renders and cleared at the end of the frame.
    /// </summary>
    public static class DebugLines
    {
        struct Segment { public Vector3 A, B; public Color Color; }

        static readonly List<Segment> Segments = new List<Segment>(4096);
        static Material _material;
        static bool _hooked;
        static int _frame = -1;

        public static void Line(Vector3 a, Vector3 b, Color color)
        {
            EnsureHooked();
            if (_frame != Time.frameCount) { Segments.Clear(); _frame = Time.frameCount; }
            Segments.Add(new Segment { A = a, B = b, Color = color });
        }

        public static void Arrow(Vector3 from, Vector3 vector, Color color, float headSize = 0.08f)
        {
            Vector3 to = from + vector;
            Line(from, to, color);
            if (vector.sqrMagnitude < 1e-6f) return;
            Vector3 dir = vector.normalized;
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.95f ? Vector3.up : Vector3.right).normalized * headSize;
            Line(to, to - dir * headSize * 2f + side, color);
            Line(to, to - dir * headSize * 2f - side, color);
        }

        public static void Polyline(IReadOnlyList<Vector3> points, Color color)
        {
            for (int i = 1; i < points.Count; i++) Line(points[i - 1], points[i], color);
        }

        public static void Circle(Vector3 centre, Vector3 normal, float radius, Color color, int segments = 24)
        {
            Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.95f ? Vector3.up : Vector3.right).normalized * radius;
            Vector3 v = Vector3.Cross(normal.normalized, u);
            Vector3 prev = centre + u;
            for (int i = 1; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                Vector3 p = centre + u * Mathf.Cos(a) + v * Mathf.Sin(a);
                Line(prev, p, color);
                prev = p;
            }
        }

        static void EnsureHooked()
        {
            if (_hooked) return;
            _hooked = true;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
        }

        static void OnEndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (_frame != Time.frameCount || Segments.Count == 0) return;
            if (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) return;
            if (_material == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null) return;
                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                _material.SetInt("_ZWrite", 0);
                _material.SetInt("_Cull", (int)CullMode.Off);
            }
            _material.SetPass(0);
            GL.PushMatrix();
            GL.LoadProjectionMatrix(camera.projectionMatrix);
            GL.modelview = camera.worldToCameraMatrix;
            GL.Begin(GL.LINES);
            for (int i = 0; i < Segments.Count; i++)
            {
                var s = Segments[i];
                GL.Color(s.Color);
                GL.Vertex(s.A);
                GL.Vertex(s.B);
            }
            GL.End();
            GL.PopMatrix();
        }
    }
}
