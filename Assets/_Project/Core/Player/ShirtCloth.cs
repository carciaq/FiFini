using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Cloth;

namespace Fifini.Core.Player
{
    /// <summary>
    /// Turns a render mesh (with UV-seam duplicates) into a cloth: coincident vertices are welded into one particle,
    /// every triangle edge becomes a structural spring and every pair of triangles sharing an edge adds a bend spring
    /// between the two opposite corners. <see cref="ParticleOfVertex"/> maps render vertices back to particles.
    /// </summary>
    public sealed class ShirtClothTopology
    {
        public ClothMesh Mesh { get; private set; }
        /// <summary>Particle index of every render vertex.</summary>
        public int[] ParticleOfVertex { get; private set; }
        /// <summary>One render vertex for every particle (its first occurrence).</summary>
        public int[] VertexOfParticle { get; private set; }
        public int ParticleCount => VertexOfParticle?.Length ?? 0;

        public static ShirtClothTopology Build(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles,
                                               IReadOnlyList<Vector2> uvs = null, float weldDistance = 1e-4f)
        {
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            if (triangles == null) throw new ArgumentNullException(nameof(triangles));
            int n = vertices.Count;
            var map = new int[n];
            var firstVertex = new List<int>();
            var cells = new Dictionary<long, List<int>>();
            float w = MathF.Max(1e-7f, weldDistance);
            float w2 = w * w;
            for (int v = 0; v < n; v++)
            {
                Vector3 p = vertices[v];
                int cx = (int)MathF.Floor(p.X / w), cy = (int)MathF.Floor(p.Y / w), cz = (int)MathF.Floor(p.Z / w);
                int found = -1;
                for (int dz = -1; dz <= 1 && found < 0; dz++)
                    for (int dy = -1; dy <= 1 && found < 0; dy++)
                        for (int dx = -1; dx <= 1 && found < 0; dx++)
                            if (cells.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out var list))
                                foreach (int k in list)
                                    if (Vector3.DistanceSquared(vertices[firstVertex[k]], p) <= w2) { found = k; break; }
                if (found < 0)
                {
                    found = firstVertex.Count;
                    firstVertex.Add(v);
                    long key = Key(cx, cy, cz);
                    if (!cells.TryGetValue(key, out var cell)) cells[key] = cell = new List<int>(1);
                    cell.Add(found);
                }
                map[v] = found;
            }

            int pc = firstVertex.Count;
            var positions = new Vector3[pc];
            var particleUv = new Vector2[pc];
            for (int k = 0; k < pc; k++)
            {
                positions[k] = vertices[firstVertex[k]];
                if (uvs != null && uvs.Count == n) particleUv[k] = uvs[firstVertex[k]];
            }

            var tris = new List<int>(triangles.Count);
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                int a = map[triangles[t]], b = map[triangles[t + 1]], c = map[triangles[t + 2]];
                if (a == b || b == c || a == c) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }

            var springs = new List<Spring>();
            var keys = new HashSet<long>();
            var edgeOpposite = new Dictionary<long, int>();
            void Add(int i, int j, SpringType type)
            {
                if (i == j) return;
                long key = PairKey(i, j);
                if (!keys.Add(key)) return;
                springs.Add(new Spring(i, j, Vector3.Distance(positions[i], positions[j]), type));
            }
            for (int t = 0; t < tris.Count; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                Add(a, b, SpringType.Structural);
                Add(b, c, SpringType.Structural);
                Add(c, a, SpringType.Structural);
            }
            for (int t = 0; t < tris.Count; t += 3)
            {
                for (int e = 0; e < 3; e++)
                {
                    int i = tris[t + e], j = tris[t + (e + 1) % 3], opp = tris[t + (e + 2) % 3];
                    long key = PairKey(i, j);
                    if (edgeOpposite.TryGetValue(key, out int other)) Add(opp, other, SpringType.Bend);
                    else edgeOpposite[key] = opp;
                }
            }

            return new ShirtClothTopology
            {
                Mesh = new ClothMesh
                {
                    Positions = positions,
                    UVs = particleUv,
                    Triangles = tris.ToArray(),
                    Springs = springs,
                    ResolutionX = pc,
                    ResolutionY = 1,
                },
                ParticleOfVertex = map,
                VertexOfParticle = firstVertex.ToArray(),
            };
        }

        static long Key(int x, int y, int z) =>
            ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        static long PairKey(int i, int j) => i < j ? ((long)i << 32) | (uint)j : ((long)j << 32) | (uint)i;
    }

    /// <summary>
    /// The max-distance constraint that ties a simulated shirt to its skinned pose: every particle may move at most
    /// <c>maxDistance[k]</c> away from where skinning puts it (0 = glued: collar, shoulders; a few cm at the hem and
    /// sleeves). Applied after each cloth step, so the cloth can ripple freely inside its sphere but never drifts off
    /// the body or explodes when the character moves fast.
    /// </summary>
    public static class ShirtMaxDistance
    {
        /// <summary>Particles whose max distance is below this are pinned to their skinned position instead.</summary>
        public const float PinThreshold = 0.002f;

        /// <summary>
        /// Max distance from a stiffness parameter (0 = held, 1 = free): <c>max · s^exponent</c>, so the shirt is firm
        /// over the chest and loosens toward the hem.
        /// </summary>
        public static float FromStiffness(float stiffness, float max, float exponent = 1.5f)
        {
            stiffness = System.Math.Clamp(stiffness, 0f, 1f);
            return MathF.Max(0f, max) * MathF.Pow(stiffness, MathF.Max(0.1f, exponent));
        }

        /// <summary>
        /// Projects every particle back inside its sphere (centre <paramref name="targets"/>[k], radius
        /// <paramref name="maxDistance"/>[k]). <paramref name="velocityKeep"/> is how much of the correction turns into
        /// Verlet velocity: 0 moves the previous position by the same amount (no velocity change), 1 leaves it (the
        /// particle is dragged along with the body). Returns how many particles were corrected.
        /// </summary>
        public static int Project(Vector3[] positions, Vector3[] previous, Vector3[] targets, float[] maxDistance,
                                  float velocityKeep = 0.5f)
        {
            if (positions == null || targets == null || maxDistance == null) return 0;
            int n = System.Math.Min(positions.Length, System.Math.Min(targets.Length, maxDistance.Length));
            int corrected = 0;
            float carry = 1f - System.Math.Clamp(velocityKeep, 0f, 1f);
            for (int k = 0; k < n; k++)
            {
                Vector3 d = positions[k] - targets[k];
                float r = maxDistance[k];
                float len2 = d.LengthSquared();
                if (len2 <= r * r) continue;
                float len = MathF.Sqrt(len2);
                Vector3 p = targets[k] + d * (r / len);
                Vector3 shift = p - positions[k];
                positions[k] = p;
                if (previous != null && k < previous.Length) previous[k] += shift * carry;
                corrected++;
            }
            return corrected;
        }
    }
}
