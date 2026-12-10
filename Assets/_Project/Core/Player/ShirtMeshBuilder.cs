using System;
using System.Collections.Generic;
using System.Numerics;

namespace Fifini.Core.Player
{
    /// <summary>Which part of the body a sample point (or shirt vertex) belongs to.</summary>
    public enum ShirtBodyPart : byte { Other, Torso, LeftArm, RightArm }

    /// <summary>A point of the body surface in the bind pose (world metres) with the part it belongs to.</summary>
    public struct ShirtBodyPoint
    {
        public Vector3 Position;
        public ShirtBodyPart Part;

        public ShirtBodyPoint(Vector3 position, ShirtBodyPart part)
        {
            Position = position;
            Part = part;
        }
    }

    /// <summary>Joint positions of the bind pose the shirt is fitted to (world metres).</summary>
    public sealed class ShirtSkeleton
    {
        public Vector3 Hips, Neck;
        /// <summary>Shoulder joints (top of the upper arm bones) and elbows.</summary>
        public Vector3 LeftShoulder, LeftElbow, RightShoulder, RightElbow;
        /// <summary>Character forward and up (unit vectors).</summary>
        public Vector3 Forward = Vector3.UnitZ, Up = Vector3.UnitY;

        public Vector3 Right => Vector3.Normalize(Vector3.Cross(Up, Forward));
    }

    public sealed class ShirtFitSettings
    {
        /// <summary>Gap between the body surface and the shirt, m.</summary>
        public float Offset = 0.015f;
        /// <summary>Vertices around the torso.</summary>
        public int Segments = 32;
        /// <summary>Rings from hem to collar.</summary>
        public int Rings = 17;
        /// <summary>Hem height below the hip joint, m.</summary>
        public float HemBelowHips = 0.12f;
        /// <summary>Collar height relative to the neck joint, m (negative = lower).</summary>
        public float CollarOffset = 0.005f;
        /// <summary>Extra upward offset of the rings over the shoulders (a horizontal offset alone would leave the
        /// shoulder tops touching the shirt), m.</summary>
        public float ShoulderLift = 0.02f;
        public int SleeveSegments = 14;
        public int SleeveRings = 5;
        /// <summary>Sleeve length as a fraction of the upper arm.</summary>
        public float SleeveLength = 0.5f;
        /// <summary>How far the sleeve starts inside the torso tube (overlap so no gap opens), m.</summary>
        public float SleeveInset = 0.05f;
        /// <summary>Scale of the hidden first sleeve ring (it must stay inside the torso tube's armhole).</summary>
        public float SleeveRootScale = 1.05f;
        /// <summary>Fraction of the texture's U range used by the torso; sleeves use the rest.</summary>
        public float TorsoUvWidth = 0.8f;
        /// <summary>Stiffness (ripple mask) is 0 (no ripple) above this height below the shoulder joints, m.</summary>
        public float PinnedBelowShoulder = 0.02f;
    }

    /// <summary>
    /// Shirt geometry: one torso tube and two sleeve tubes (separate pieces that overlap at the armholes).
    /// Columns are duplicated at the UV seam. The shirt is a plain skinned mesh (no cloth simulation); its motion is
    /// a vertex-shader ripple (Fifini/Shirt) weighted by <see cref="Stiffness"/>.
    /// </summary>
    public sealed class ShirtMeshData
    {
        public Vector3[] Positions;
        public Vector2[] UVs;
        public int[] Triangles;
        /// <summary>Ripple mask: 0 = held to the body (collar, shoulders), 1 = freest (hem, cuffs). Stored in the
        /// shirt mesh's UV2.x; the Fifini/Shirt shader scales its wind/speed ripple by it.</summary>
        public float[] Stiffness;
        public ShirtBodyPart[] Parts;
        public int TorsoSegments, TorsoRings, SleeveSegments, SleeveRings;
        /// <summary>Index of the first vertex of the torso, left sleeve and right sleeve tubes.</summary>
        public int TorsoStart, LeftSleeveStart, RightSleeveStart;
        public int VertexCount => Positions?.Length ?? 0;
    }

    /// <summary>
    /// Fits a T-shirt around a body in its bind pose (T-pose). The torso is a stack of rings: at each height the body
    /// points of the torso are binned by angle around the trunk axis and the ring follows the outermost point of
    /// each bin plus <see cref="ShirtFitSettings.Offset"/> (smoothed around and between rings). Sleeves are rings
    /// around the upper-arm axis fitted the same way. Pure geometry, so it is tested without Unity; the editor
    /// supplies the body points (Beta_Surface vertices classified by their dominant bone).
    /// </summary>
    public static class ShirtMeshBuilder
    {
        public static ShirtMeshData Build(IReadOnlyList<ShirtBodyPoint> body, ShirtSkeleton skeleton,
                                          ShirtFitSettings settings = null)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (skeleton == null) throw new ArgumentNullException(nameof(skeleton));
            settings ??= new ShirtFitSettings();
            int segs = System.Math.Max(8, settings.Segments);
            int rings = System.Math.Max(4, settings.Rings);
            int sSegs = System.Math.Max(6, settings.SleeveSegments);
            int sRings = System.Math.Max(3, settings.SleeveRings);

            var positions = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var stiff = new List<float>();
            var parts = new List<ShirtBodyPart>();
            var ringCentre = new List<Vector3>();

            var data = new ShirtMeshData
            {
                TorsoSegments = segs, TorsoRings = rings, SleeveSegments = sSegs, SleeveRings = sRings,
                TorsoStart = 0,
            };

            BuildTorso(body, skeleton, settings, segs, rings, positions, uvs, tris, stiff, parts, ringCentre);
            data.LeftSleeveStart = positions.Count;
            BuildSleeve(body, skeleton, settings, true, sSegs, sRings, positions, uvs, tris, stiff, parts, ringCentre);
            data.RightSleeveStart = positions.Count;
            BuildSleeve(body, skeleton, settings, false, sSegs, sRings, positions, uvs, tris, stiff, parts, ringCentre);

            data.Positions = positions.ToArray();
            data.UVs = uvs.ToArray();
            data.Triangles = tris.ToArray();
            data.Stiffness = stiff.ToArray();
            data.Parts = parts.ToArray();
            return data;
        }

        /// <summary>Direction around the trunk: θ = 0 left side, π/2 front, π right side, 3π/2 back.</summary>
        static Vector3 AroundTrunk(float theta, Vector3 right, Vector3 forward) =>
            -MathF.Cos(theta) * right + MathF.Sin(theta) * forward;

        static void BuildTorso(IReadOnlyList<ShirtBodyPoint> body, ShirtSkeleton sk, ShirtFitSettings s, int segs,
                               int rings, List<Vector3> positions, List<Vector2> uvs, List<int> tris,
                               List<float> stiff, List<ShirtBodyPart> parts, List<Vector3> ringCentre)
        {
            Vector3 up = Vector3.Normalize(sk.Up);
            Vector3 right = sk.Right;
            Vector3 forward = Vector3.Normalize(Vector3.Cross(right, up));
            float hipsY = Vector3.Dot(sk.Hips, up);
            float neckY = Vector3.Dot(sk.Neck, up);
            float shoulderY = 0.5f * (Vector3.Dot(sk.LeftShoulder, up) + Vector3.Dot(sk.RightShoulder, up));
            float hemY = hipsY - s.HemBelowHips;
            float collarY = neckY + s.CollarOffset;
            if (collarY <= hemY + 0.1f) collarY = hemY + 0.1f;
            float spacing = (collarY - hemY) / (rings - 1);
            float slab = MathF.Max(0.012f, spacing * 0.6f);

            // Torso points once, with their height.
            var torso = new List<Vector3>();
            foreach (var p in body)
                if (p.Part == ShirtBodyPart.Torso) torso.Add(p.Position);

            var radius = new float[rings, segs];
            var centres = new Vector3[rings];
            Vector3 trunk = 0.5f * (sk.Hips + sk.Neck);
            for (int j = 0; j < rings; j++)
            {
                float y = hemY + spacing * j;
                // Centre: mean of the slab's points (falls back to the trunk line).
                Vector3 c = Vector3.Zero;
                int n = 0;
                foreach (var p in torso)
                {
                    if (MathF.Abs(Vector3.Dot(p, up) - y) > slab) continue;
                    c += p;
                    n++;
                }
                c = n > 0 ? c / n : trunk;
                c = c - up * Vector3.Dot(c, up) + up * y;
                centres[j] = c;

                var bins = new float[segs];
                for (int i = 0; i < segs; i++) bins[i] = -1f;
                foreach (var p in torso)
                {
                    if (MathF.Abs(Vector3.Dot(p, up) - y) > slab) continue;
                    Vector3 d = p - c;
                    float x = -Vector3.Dot(d, right), z = Vector3.Dot(d, forward);
                    float r = MathF.Sqrt(x * x + z * z);
                    float theta = MathF.Atan2(z, x);
                    if (theta < 0f) theta += 2f * MathF.PI;
                    int bin = (int)MathF.Round(theta / (2f * MathF.PI) * segs) % segs;
                    for (int k = -1; k <= 1; k++)
                    {
                        int b = (bin + k + segs) % segs;
                        if (r > bins[b]) bins[b] = r;
                    }
                }
                FillCircular(bins, 0.15f);
                for (int i = 0; i < segs; i++) radius[j, i] = bins[i];
            }

            SmoothRadii(radius, rings, segs);

            // Vertices: segs + 1 columns (seam duplicated for UVs).
            for (int j = 0; j < rings; j++)
            {
                float y = hemY + spacing * j;
                float lift = s.ShoulderLift * SmoothStep(shoulderY - 0.08f, shoulderY + 0.02f, y);
                float pinTop = shoulderY - s.PinnedBelowShoulder;
                float st = System.Math.Clamp((pinTop - y) / MathF.Max(1e-3f, pinTop - hemY), 0f, 1f);
                if (j >= rings - 2) st = 0f;
                for (int i = 0; i <= segs; i++)
                {
                    int ii = i % segs;
                    float theta = 2f * MathF.PI * ii / segs;
                    Vector3 dir = AroundTrunk(theta, right, forward);
                    positions.Add(centres[j] + dir * (radius[j, ii] + s.Offset) + up * lift);
                    uvs.Add(new Vector2(s.TorsoUvWidth * i / segs, j / (float)(rings - 1)));
                    stiff.Add(st);
                    parts.Add(ShirtBodyPart.Torso);
                    ringCentre.Add(centres[j] + up * lift);
                }
            }
            AddTubeTriangles(0, segs + 1, rings, positions, ringCentre, tris);
        }

        static void BuildSleeve(IReadOnlyList<ShirtBodyPoint> body, ShirtSkeleton sk, ShirtFitSettings s, bool left,
                                int segs, int rings, List<Vector3> positions, List<Vector2> uvs, List<int> tris,
                                List<float> stiff, List<ShirtBodyPart> parts, List<Vector3> ringCentre)
        {
            Vector3 a = left ? sk.LeftShoulder : sk.RightShoulder;
            Vector3 e = left ? sk.LeftElbow : sk.RightElbow;
            var part = left ? ShirtBodyPart.LeftArm : ShirtBodyPart.RightArm;
            Vector3 axis = e - a;
            float armLength = axis.Length();
            axis = armLength > 1e-5f ? axis / armLength : (left ? -sk.Right : sk.Right);
            Vector3 up = Vector3.Normalize(sk.Up);
            Vector3 u0 = up - axis * Vector3.Dot(up, axis);
            if (u0.LengthSquared() < 1e-6f) u0 = sk.Forward - axis * Vector3.Dot(sk.Forward, axis);
            u0 = Vector3.Normalize(u0);
            Vector3 w0 = Vector3.Normalize(Vector3.Cross(axis, u0));

            float t0 = -s.SleeveInset, t1 = s.SleeveLength * armLength;
            float spacing = (t1 - t0) / (rings - 1);
            float slab = MathF.Max(0.012f, spacing * 0.6f);
            var radius = new float[rings, segs];
            for (int k = 0; k < rings; k++)
            {
                float t = t0 + spacing * k;
                var bins = new float[segs];
                for (int i = 0; i < segs; i++) bins[i] = -1f;
                foreach (var p in body)
                {
                    if (p.Part != part) continue;
                    Vector3 d = p.Position - a;
                    float along = Vector3.Dot(d, axis);
                    if (MathF.Abs(along - t) > slab) continue;
                    Vector3 radial = d - axis * along;
                    float x = Vector3.Dot(radial, u0), z = Vector3.Dot(radial, w0);
                    float r = MathF.Sqrt(x * x + z * z);
                    float phi = MathF.Atan2(z, x);
                    if (phi < 0f) phi += 2f * MathF.PI;
                    int bin = (int)MathF.Round(phi / (2f * MathF.PI) * segs) % segs;
                    for (int q = -1; q <= 1; q++)
                    {
                        int b = (bin + q + segs) % segs;
                        if (r > bins[b]) bins[b] = r;
                    }
                }
                FillCircular(bins, -1f);
                for (int i = 0; i < segs; i++) radius[k, i] = bins[i];
            }
            // Rings without points (inside the torso) copy the nearest fitted ring.
            for (int k = 0; k < rings; k++)
            {
                if (radius[k, 0] >= 0f) continue;
                int src = -1;
                for (int q = 1; q < rings && src < 0; q++)
                {
                    if (k + q < rings && radius[k + q, 0] >= 0f) src = k + q;
                    else if (k - q >= 0 && radius[k - q, 0] >= 0f) src = k - q;
                }
                for (int i = 0; i < segs; i++) radius[k, i] = src >= 0 ? radius[src, i] : 0.055f;
            }
            SmoothRadii(radius, rings, segs);
            for (int i = 0; i < segs; i++) radius[0, i] *= s.SleeveRootScale;

            float vMin = left ? 0.02f : 0.52f, vMax = left ? 0.48f : 0.98f;
            int start = positions.Count;
            for (int k = 0; k < rings; k++)
            {
                float t = t0 + spacing * k;
                Vector3 c = a + axis * t;
                float st = k <= 1 ? 0f : (k - 1f) / (rings - 2f);
                for (int i = 0; i <= segs; i++)
                {
                    int ii = i % segs;
                    float phi = 2f * MathF.PI * ii / segs;
                    Vector3 dir = MathF.Cos(phi) * u0 + MathF.Sin(phi) * w0;
                    positions.Add(c + dir * (radius[k, ii] + s.Offset));
                    float u = s.TorsoUvWidth + (1f - s.TorsoUvWidth) * i / segs;
                    uvs.Add(new Vector2(u, vMin + (vMax - vMin) * k / (rings - 1f)));
                    stiff.Add(st);
                    parts.Add(part);
                    ringCentre.Add(c);
                }
            }
            AddTubeTriangles(start, segs + 1, rings, positions, ringCentre, tris);
        }

        /// <summary>Two triangles per quad, wound so that cross(b − a, c − a) points away from the ring centre
        /// (the front face in Unity and the cloth's normal direction).</summary>
        static void AddTubeTriangles(int start, int columns, int rings, List<Vector3> positions,
                                     List<Vector3> ringCentre, List<int> tris)
        {
            int first = tris.Count;
            for (int j = 0; j < rings - 1; j++)
                for (int i = 0; i < columns - 1; i++)
                {
                    int a = start + j * columns + i, b = a + 1, c = a + columns, d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }

            // Orientation check on the whole tube: flip if most triangles face inward.
            float score = 0f;
            for (int t = first; t < tris.Count; t += 3)
            {
                Vector3 pa = positions[tris[t]], pb = positions[tris[t + 1]], pc = positions[tris[t + 2]];
                Vector3 n = Vector3.Cross(pb - pa, pc - pa);
                Vector3 outward = (pa + pb + pc) / 3f - ringCentre[tris[t]];
                score += Vector3.Dot(n, outward);
            }
            if (score >= 0f) return;
            for (int t = first; t < tris.Count; t += 3)
            {
                int tmp = tris[t + 1];
                tris[t + 1] = tris[t + 2];
                tris[t + 2] = tmp;
            }
        }

        /// <summary>Fills empty bins (&lt; 0) by linear interpolation between the nearest filled bins, circularly.</summary>
        static void FillCircular(float[] bins, float emptyValue)
        {
            int n = bins.Length;
            int filled = 0;
            for (int i = 0; i < n; i++) if (bins[i] >= 0f) filled++;
            if (filled == 0)
            {
                for (int i = 0; i < n; i++) bins[i] = emptyValue;
                return;
            }
            var src = (float[])bins.Clone();
            for (int i = 0; i < n; i++)
            {
                if (src[i] >= 0f) continue;
                int l = 1, r = 1;
                while (src[(i - l + n) % n] < 0f) l++;
                while (src[(i + r) % n] < 0f) r++;
                float vl = src[(i - l + n) % n], vr = src[(i + r) % n];
                bins[i] = vl + (vr - vl) * l / (l + r);
            }
        }

        /// <summary>One pass of [1 2 1] smoothing around each ring, then between interior rings. A radius never
        /// shrinks (the shirt must stay outside the body), smoothing only fills dips.</summary>
        static void SmoothRadii(float[,] r, int rings, int segs)
        {
            var tmp = new float[segs];
            for (int j = 0; j < rings; j++)
            {
                for (int i = 0; i < segs; i++)
                    tmp[i] = 0.25f * r[j, (i - 1 + segs) % segs] + 0.5f * r[j, i] + 0.25f * r[j, (i + 1) % segs];
                for (int i = 0; i < segs; i++) r[j, i] = MathF.Max(r[j, i], tmp[i]);
            }
            var copy = (float[,])r.Clone();
            for (int j = 1; j < rings - 1; j++)
                for (int i = 0; i < segs; i++)
                    r[j, i] = MathF.Max(copy[j, i], 0.25f * copy[j - 1, i] + 0.5f * copy[j, i] + 0.25f * copy[j + 1, i]);
        }

        static float SmoothStep(float a, float b, float x)
        {
            float t = System.Math.Clamp((x - a) / MathF.Max(1e-5f, b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
