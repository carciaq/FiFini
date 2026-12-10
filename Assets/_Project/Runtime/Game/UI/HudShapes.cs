using UnityEngine;
using UnityEngine.UIElements;

namespace Fifini.Runtime.Game
{
    /// <summary>
    /// G3a: a heart drawn with the UI Toolkit vector API (no font glyph or texture needed). <see cref="Lost"/> switches
    /// it to the dim colour and adds the USS class <c>heart--lost</c> (which shrinks / fades it with a transition).
    /// </summary>
    public sealed class HudHeart : VisualElement
    {
        public static readonly Color FullColor = new Color(1f, 0.33f, 0.42f, 1f);
        public static readonly Color LostColor = new Color(1f, 1f, 1f, 0.22f);

        bool _lost;

        public HudHeart()
        {
            AddToClassList("heart");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public bool Lost
        {
            get => _lost;
            set
            {
                if (_lost == value) return;
                _lost = value;
                EnableInClassList("heart--lost", value);
                MarkDirtyRepaint();
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            if (r.width <= 0f || r.height <= 0f) return;
            float w = r.width, h = r.height;
            Vector2 P(float x, float y) => new Vector2(r.x + x * w, r.y + y * h);

            var p = ctx.painter2D;
            p.fillColor = _lost ? LostColor : FullColor;
            p.BeginPath();
            p.MoveTo(P(0.5f, 0.92f));
            p.BezierCurveTo(P(0.15f, 0.66f), P(0f, 0.46f), P(0f, 0.29f));
            p.BezierCurveTo(P(0f, 0.12f), P(0.13f, 0.02f), P(0.27f, 0.02f));
            p.BezierCurveTo(P(0.38f, 0.02f), P(0.46f, 0.09f), P(0.5f, 0.19f));
            p.BezierCurveTo(P(0.54f, 0.09f), P(0.62f, 0.02f), P(0.73f, 0.02f));
            p.BezierCurveTo(P(0.87f, 0.02f), P(1f, 0.12f), P(1f, 0.29f));
            p.BezierCurveTo(P(1f, 0.46f), P(0.85f, 0.66f), P(0.5f, 0.92f));
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>
    /// G3a: an arrow drawn with the vector API, pointing <see cref="AngleDegrees"/> clockwise from screen-up.
    /// Used for the wind direction relative to the shot (up = toward the goal).
    /// </summary>
    public sealed class HudArrow : VisualElement
    {
        float _angle;
        Color _color = new Color(0.92f, 0.95f, 1f, 1f);

        public HudArrow()
        {
            AddToClassList("arrow");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>Degrees clockwise from up.</summary>
        public float AngleDegrees
        {
            get => _angle;
            set
            {
                if (Mathf.Approximately(_angle, value)) return;
                _angle = value;
                MarkDirtyRepaint();
            }
        }

        public Color Color
        {
            get => _color;
            set
            {
                if (_color == value) return;
                _color = value;
                MarkDirtyRepaint();
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            if (r.width <= 0f || r.height <= 0f) return;
            Vector2 c = r.center;
            float s = Mathf.Min(r.width, r.height) * 0.5f;
            float rad = _angle * Mathf.Deg2Rad;
            float sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            // Local arrow (y up, unit radius) → panel space (y down), rotated clockwise on screen.
            Vector2 P(float x, float y)
            {
                float rx = x * cos + y * sin;
                float ry = -x * sin + y * cos;
                return new Vector2(c.x + rx * s, c.y - ry * s);
            }

            var p = ctx.painter2D;
            p.fillColor = _color;
            p.BeginPath();
            p.MoveTo(P(0f, 0.95f));        // tip
            p.LineTo(P(0.55f, 0.25f));
            p.LineTo(P(0.18f, 0.25f));
            p.LineTo(P(0.18f, -0.9f));
            p.LineTo(P(-0.18f, -0.9f));
            p.LineTo(P(-0.18f, 0.25f));
            p.LineTo(P(-0.55f, 0.25f));
            p.ClosePath();
            p.Fill();
        }
    }
}
