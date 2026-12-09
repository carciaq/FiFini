using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fifini.Runtime.UI
{
    /// <summary>
    /// Compass dial for the wind heading (degrees the wind blows toward: 0° = +Z, into the pitch, drawn up; 90° = +X,
    /// drawn right — the pitch seen from above with the goal at the bottom). Click or drag to set it.
    /// Drawn with <see cref="Painter2D"/>; colours come from the USS classes <c>dial</c> (ring) and the
    /// <see cref="ArrowColor"/> property.
    /// </summary>
    public sealed class DirectionDial : VisualElement
    {
        public const string UssClass = "dial";

        float _degrees;

        public DirectionDial()
        {
            AddToClassList(UssClass);
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
        }

        /// <summary>Heading in degrees, 0..360.</summary>
        public float Degrees => _degrees;

        public Color RingColor { get; set; } = new Color(1f, 1f, 1f, 0.25f);
        public Color TickColor { get; set; } = new Color(1f, 1f, 1f, 0.45f);
        public Color ArrowColor { get; set; } = new Color(0.25f, 0.88f, 0.63f, 1f);

        /// <summary>Raised when the user changes the heading.</summary>
        public event Action<float> Changed;

        public void SetValueWithoutNotify(float degrees)
        {
            float d = Normalize(degrees);
            if (Mathf.Abs(Mathf.DeltaAngle(d, _degrees)) < 0.01f) return;
            _degrees = d;
            MarkDirtyRepaint();
        }

        static float Normalize(float degrees)
        {
            if (!float.IsFinite(degrees)) return 0f;
            float d = Mathf.Repeat(degrees, 360f);
            return d >= 360f ? 0f : d;
        }

        void OnPointerDown(PointerDownEvent e)
        {
            this.CapturePointer(e.pointerId);
            SetFromLocal(e.localPosition);
            e.StopPropagation();
        }

        void OnPointerMove(PointerMoveEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            SetFromLocal(e.localPosition);
            e.StopPropagation();
        }

        void OnPointerUp(PointerUpEvent e)
        {
            if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        void SetFromLocal(Vector2 local)
        {
            Vector2 d = local - contentRect.center;
            if (d.sqrMagnitude < 4f) return;   // too close to the centre to read an angle
            // Screen y grows downward: up on the dial (−y) is 0°, right (+x) is 90°.
            float deg = Normalize(Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg);
            _degrees = deg;
            MarkDirtyRepaint();
            Changed?.Invoke(deg);
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            if (r.width < 4f || r.height < 4f) return;
            Vector2 c = r.center;
            float radius = Mathf.Min(r.width, r.height) * 0.5f - 3f;
            var p = ctx.painter2D;

            p.lineWidth = 1.5f;
            p.strokeColor = RingColor;
            p.BeginPath();
            p.Arc(c, radius, new Angle(0f, AngleUnit.Degree), new Angle(360f, AngleUnit.Degree));
            p.Stroke();

            // N/E/S/W ticks (into the pitch, toward the corner, toward the goal, the other side).
            p.strokeColor = TickColor;
            for (int i = 0; i < 4; i++)
            {
                float a = i * 90f * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
                p.BeginPath();
                p.MoveTo(c + dir * (radius - 5f));
                p.LineTo(c + dir * radius);
                p.Stroke();
            }

            float rad = _degrees * Mathf.Deg2Rad;
            Vector2 heading = new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
            Vector2 side = new Vector2(-heading.y, heading.x);
            Vector2 tip = c + heading * (radius - 4f);
            Vector2 tail = c - heading * (radius * 0.55f);

            p.lineWidth = 2.5f;
            p.lineCap = LineCap.Round;
            p.strokeColor = ArrowColor;
            p.BeginPath();
            p.MoveTo(tail);
            p.LineTo(tip);
            p.Stroke();

            p.fillColor = ArrowColor;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(tip - heading * 9f + side * 5f);
            p.LineTo(tip - heading * 9f - side * 5f);
            p.ClosePath();
            p.Fill();
        }
    }
}
