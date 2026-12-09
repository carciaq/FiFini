using System.Collections.Generic;
using UnityEngine;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>Cross-section of a stand (metres). Local frame: x along the stand, y up, z away from the pitch.</summary>
    public sealed class StandProfile
    {
        public float FrontWall = 1.4f;
        public int LowerRows = 24;
        public float LowerTread = 0.85f;
        public float LowerRiser = 0.42f;
        /// <summary>Walkway between tiers (0 = single tier).</summary>
        public float ConcourseDepth = 2.2f;
        public float ConcourseWall = 1.2f;
        public int UpperRows = 16;
        public float UpperTread = 0.85f;
        public float UpperRiser = 0.58f;
        public float RoofClearance = 4f;
        /// <summary>Fraction of the stand depth covered by the roof (from the back).</summary>
        public float RoofCover = 0.75f;
        public float RoofThickness = 0.7f;

        public float Depth => LowerRows * LowerTread + (UpperRows > 0 ? ConcourseDepth + UpperRows * UpperTread : 0f);

        /// <summary>Approximate height of the last row.</summary>
        public float TopRowHeight => FrontWall + LowerRows * LowerRiser +
                                     (UpperRows > 0 ? ConcourseWall + UpperRows * UpperRiser : 0f);

        public float RoofHeight => TopRowHeight + RoofClearance;
    }

    /// <summary>Builds a stepped, seated stand with back wall, end caps and a cantilevered roof.</summary>
    public static class StandMeshBuilder
    {
        // Vertex colours are used as linear albedo by Fifini/StadiumStand.
        static readonly Color Concrete = new Color(0.42f, 0.42f, 0.4f, 0f);
        static readonly Color Painted = new Color(0.03f, 0.06f, 0.16f, 0f);
        static readonly Color RoofTop = new Color(0.2f, 0.22f, 0.24f, 0f);
        static readonly Color RoofUnder = new Color(0.55f, 0.56f, 0.57f, 0f);
        static readonly Color Seating = new Color(1f, 1f, 1f, 1f);   // alpha 1 = crowd in Fifini/StadiumStand

        struct Seg
        {
            public Vector2 A, B;    // (z, y)
            public Color Color;
            public float V0, V1;    // crowd row coordinate
        }

        public static Mesh Build(StandProfile p, float length, string name)
        {
            var segs = new List<Seg>();
            var outline = new List<Vector2> { new Vector2(0f, 0f) };
            Vector2 cur = new Vector2(0f, 0f);

            void Add(Vector2 next, Color c, float v0 = 0f, float v1 = 0f)
            {
                segs.Add(new Seg { A = cur, B = next, Color = c, V0 = v0, V1 = v1 });
                outline.Add(next);
                cur = next;
            }

            Add(new Vector2(0f, p.FrontWall), Painted);
            int row = 0;
            for (int i = 0; i < p.LowerRows; i++, row++)
            {
                if (i > 0) Add(cur + new Vector2(0f, p.LowerRiser), Seating, row, row + 0.5f);
                Add(cur + new Vector2(p.LowerTread, 0f), Seating, row + 0.5f, row + 1f);
            }
            if (p.UpperRows > 0)
            {
                Add(cur + new Vector2(0f, p.LowerRiser), Concrete);            // last lower riser (no seat)
                Add(cur + new Vector2(p.ConcourseDepth, 0f), Concrete);        // concourse floor
                Add(cur + new Vector2(0f, p.ConcourseWall - p.LowerRiser + p.UpperRiser), Painted); // tier balcony
                for (int i = 0; i < p.UpperRows; i++, row++)
                {
                    if (i > 0) Add(cur + new Vector2(0f, p.UpperRiser), Seating, row, row + 0.5f);
                    Add(cur + new Vector2(p.UpperTread, 0f), Seating, row + 0.5f, row + 1f);
                }
            }
            float back = cur.x;
            float roofY = Mathf.Max(p.RoofHeight, cur.y + 2.5f);
            Add(new Vector2(back, roofY), Concrete);                            // back wall, inner face

            var b = new SceneMeshBuilder();
            float hx = length * 0.5f;

            foreach (var s in segs)
            {
                Vector2 t = s.B - s.A;
                if (t.sqrMagnitude < 1e-8f) continue;
                Vector3 normal = new Vector3(0f, t.x, -t.y).normalized;
                var a0 = new Vector3(-hx, s.A.y, s.A.x);
                var a1 = new Vector3(hx, s.A.y, s.A.x);
                var b1 = new Vector3(hx, s.B.y, s.B.x);
                var b0 = new Vector3(-hx, s.B.y, s.B.x);
                b.AddQuad(a0, a1, b1, b0, normal, s.Color,
                    new Vector2(-hx, s.V0), new Vector2(hx, s.V0), new Vector2(hx, s.V1), new Vector2(-hx, s.V1));
            }

            // Back face (outside), end caps.
            b.AddQuad(new Vector3(-hx, 0f, back), new Vector3(hx, 0f, back), new Vector3(hx, roofY, back),
                new Vector3(-hx, roofY, back), Vector3.forward, Concrete);
            var cap = new List<Vector3>();
            cap.Add(new Vector3(0f, 0f, back));
            foreach (var o in outline) cap.Add(new Vector3(0f, o.y, o.x));
            var left = new List<Vector3>();
            var right = new List<Vector3>();
            foreach (var c in cap)
            {
                left.Add(new Vector3(-hx, c.y, c.z));
                right.Add(new Vector3(hx, c.y, c.z));
            }
            b.AddFan(left, Vector3.left, Concrete);
            b.AddFan(right, Vector3.right, Concrete);

            // Roof: slab over the back part of the stand, slightly overhanging the ends.
            float roofFront = back * (1f - p.RoofCover);
            var rMin = new Vector3(-hx - 1f, roofY, roofFront);
            var rMax = new Vector3(hx + 1f, roofY + p.RoofThickness, back + 0.8f);
            AddRoof(b, rMin, rMax);

            return b.ToMesh(name);
        }

        static void AddRoof(SceneMeshBuilder b, Vector3 min, Vector3 max)
        {
            Vector3 p000 = new Vector3(min.x, min.y, min.z), p100 = new Vector3(max.x, min.y, min.z);
            Vector3 p010 = new Vector3(min.x, max.y, min.z), p110 = new Vector3(max.x, max.y, min.z);
            Vector3 p001 = new Vector3(min.x, min.y, max.z), p101 = new Vector3(max.x, min.y, max.z);
            Vector3 p011 = new Vector3(min.x, max.y, max.z), p111 = new Vector3(max.x, max.y, max.z);
            b.AddQuad(p010, p110, p111, p011, Vector3.up, RoofTop);
            b.AddQuad(p000, p100, p101, p001, Vector3.down, RoofUnder);
            b.AddQuad(p000, p100, p110, p010, Vector3.back, Painted);      // fascia facing the pitch
            b.AddQuad(p001, p101, p111, p011, Vector3.forward, RoofTop);
            b.AddQuad(p000, p001, p011, p010, Vector3.left, RoofTop);
            b.AddQuad(p100, p101, p111, p110, Vector3.right, RoofTop);
        }
    }
}
