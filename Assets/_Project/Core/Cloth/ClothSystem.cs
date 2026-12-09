using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.Time;

namespace Fifini.Core.Cloth
{
    public enum SpringType : byte { Structural, Shear, Bend }

    public struct Spring
    {
        public int A, B;
        public float RestLength;
        public SpringType Type;

        public Spring(int a, int b, float rest, SpringType type) { A = a; B = b; RestLength = rest; Type = type; }
    }

    /// <summary>
    /// Mass-spring cloth on a regular particle grid, integrated with Verlet and solved with iterative distance
    /// constraints (one per spring). Pinned particles (inverse mass 0) follow <see cref="SetPinTarget"/>.
    ///
    /// CONTRACT (see docs/CONTRACTS.md): public members here are used by Runtime (rendering), the replay
    /// recorder, set pieces and the player shirt. Workstream B1 owns the internals and may optimize them, but
    /// must keep these members and their meaning.
    /// </summary>
    public sealed class ClothSystem : ISimulated, IReplayable
    {
        public ClothSystem(string id, int resolutionX, int resolutionY, Vector3[] restPositions,
                           ClothSettings settings, PhysicsEnvironment environment)
        {
            if (resolutionX < 2 || resolutionY < 2) throw new ArgumentException("Cloth needs at least 2×2 particles.");
            if (restPositions == null || restPositions.Length != resolutionX * resolutionY)
                throw new ArgumentException("restPositions length must be resolutionX * resolutionY.");

            ReplayId = id;
            ResolutionX = resolutionX;
            ResolutionY = resolutionY;
            Settings = settings ?? new ClothSettings();
            Environment = environment ?? new PhysicsEnvironment();

            int n = restPositions.Length;
            Positions = (Vector3[])restPositions.Clone();
            PreviousPositions = (Vector3[])restPositions.Clone();
            RestPositions = (Vector3[])restPositions.Clone();
            PinTargets = (Vector3[])restPositions.Clone();
            Normals = new Vector3[n];
            InverseMass = new float[n];
            _forces = new Vector3[n];

            BuildTriangles();
            BuildSprings();
            RecomputeMasses();
            RecomputeNormals();
        }

        /// <summary>Builds a flat rectangular cloth: particle (i, j) at origin + u·i/(resX-1) + v·j/(resY-1).</summary>
        public static ClothSystem CreateGrid(string id, int resolutionX, int resolutionY, Vector3 origin,
                                             Vector3 edgeU, Vector3 edgeV, ClothSettings settings,
                                             PhysicsEnvironment environment)
        {
            var pts = new Vector3[resolutionX * resolutionY];
            for (int j = 0; j < resolutionY; j++)
                for (int i = 0; i < resolutionX; i++)
                    pts[j * resolutionX + i] = origin + edgeU * (i / (float)(resolutionX - 1))
                                                      + edgeV * (j / (float)(resolutionY - 1));
            return new ClothSystem(id, resolutionX, resolutionY, pts, settings, environment);
        }

        // ---------- public state (read by renderers / debug views) ----------
        public string ReplayId { get; }
        public int ResolutionX { get; }
        public int ResolutionY { get; }
        public int ParticleCount => Positions.Length;
        public Vector3[] Positions { get; }
        public Vector3[] PreviousPositions { get; }
        public Vector3[] RestPositions { get; }
        public Vector3[] Normals { get; }
        /// <summary>0 for pinned particles.</summary>
        public float[] InverseMass { get; }
        /// <summary>Where each pinned particle is held. Update every frame for moving anchors.</summary>
        public Vector3[] PinTargets { get; }
        /// <summary>Triangle index list (3 indices per triangle); normals follow the right-hand rule.</summary>
        public int[] Triangles { get; private set; }
        public List<Spring> Springs { get; } = new List<Spring>();
        public List<ICollisionShape> Colliders { get; } = new List<ICollisionShape>();
        public ClothSettings Settings { get; set; }
        public PhysicsEnvironment Environment { get; set; }
        public bool Enabled { get; set; } = true;

        public int Index(int i, int j) => j * ResolutionX + i;

        /// <summary>Called for each particle-collider contact: (particle index, collider, normal, relative speed).</summary>
        public event Action<int, ICollisionShape, Vector3, float> Contact;

        // ---------- pins ----------
        public void Pin(int index, bool pinned = true)
        {
            PinTargets[index] = Positions[index];
            _pinned ??= new bool[ParticleCount];
            _pinned[index] = pinned;
            RecomputeMasses();
        }

        public bool IsPinned(int index) => _pinned != null && _pinned[index];

        public void SetPinTarget(int index, Vector3 target) => PinTargets[index] = target;

        // ---------- simulation ----------
        public void Step(float dt, float time)
        {
            if (!Enabled || dt <= 0f) return;
            int n = ParticleCount;
            var s = Settings;
            var env = Environment;

            _lastDt = dt; // fixed step: the previous step used the same dt, so (x - xPrev) / dt is the velocity
            ComputeAerodynamicForces(time);

            float damp = MathF.Max(0f, 1f - s.Damping * dt);
            float dt2 = dt * dt;
            for (int k = 0; k < n; k++)
            {
                if (InverseMass[k] == 0f)
                {
                    PreviousPositions[k] = Positions[k];
                    Positions[k] = PinTargets[k];
                    continue;
                }
                Vector3 x = Positions[k];
                Vector3 v = (x - PreviousPositions[k]) * damp;
                Vector3 a = env.Gravity + _forces[k] * InverseMass[k];
                PreviousPositions[k] = x;
                Positions[k] = x + v + a * dt2;
            }

            int iters = System.Math.Max(1, s.Iterations);
            float kS = IterationStiffness(s.StructuralStiffness, iters);
            float kH = IterationStiffness(s.ShearStiffness, iters);
            float kB = IterationStiffness(s.BendStiffness, iters);
            for (int it = 0; it < iters; it++)
            {
                for (int c = 0; c < Springs.Count; c++)
                {
                    var sp = Springs[c];
                    float k = sp.Type == SpringType.Structural ? kS : sp.Type == SpringType.Shear ? kH : kB;
                    SolveDistance(sp.A, sp.B, sp.RestLength, k);
                }
                SolveCollisions(dt, it == iters - 1);
            }

            RecomputeNormals();
        }

        static float IterationStiffness(float stiffness, int iterations)
        {
            stiffness = System.Math.Clamp(stiffness, 0f, 1f);
            return 1f - MathF.Pow(1f - stiffness, 1f / iterations);
        }

        void SolveDistance(int a, int b, float rest, float k)
        {
            float wa = InverseMass[a], wb = InverseMass[b];
            float w = wa + wb;
            if (w == 0f) return;
            Vector3 d = Positions[b] - Positions[a];
            float len = d.Length();
            if (len < VectorUtil.Epsilon) return;
            Vector3 corr = d * ((len - rest) / (len * w) * k);
            Positions[a] += corr * wa;
            Positions[b] -= corr * wb;
        }

        void SolveCollisions(float dt, bool reportContacts)
        {
            if (Colliders.Count == 0) return;
            float r = Settings.ParticleRadius;
            for (int k = 0; k < ParticleCount; k++)
            {
                if (InverseMass[k] == 0f) continue;
                for (int c = 0; c < Colliders.Count; c++)
                {
                    var shape = Colliders[c];
                    if (!shape.Intersect(Positions[k], r, out var nrm, out var depth)) continue;
                    Positions[k] += nrm * depth;

                    // Friction: remove part of the tangential motion relative to the collider surface.
                    Vector3 vel = (Positions[k] - PreviousPositions[k]) - shape.SurfaceVelocity(Positions[k]) * dt;
                    Vector3 vt = vel - nrm * Vector3.Dot(vel, nrm);
                    PreviousPositions[k] += vt * shape.Friction;

                    if (reportContacts) Contact?.Invoke(k, shape, nrm, -Vector3.Dot(vel, nrm) / dt);
                }
            }
        }

        void ComputeAerodynamicForces(float time)
        {
            Array.Clear(_forces, 0, _forces.Length);
            var s = Settings;
            var env = Environment;
            float rho = env.AirDensity * env.DragMultiplier;
            for (int t = 0; t < Triangles.Length; t += 3)
            {
                int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
                Vector3 pa = Positions[a], pb = Positions[b], pc = Positions[c];
                Vector3 cross = Vector3.Cross(pb - pa, pc - pa);
                float twiceArea = cross.Length();
                if (twiceArea < VectorUtil.Epsilon) continue;
                Vector3 n = cross / twiceArea;
                Vector3 centre = (pa + pb + pc) / 3f;
                Vector3 vCloth = ((pa - PreviousPositions[a]) + (pb - PreviousPositions[b]) + (pc - PreviousPositions[c]))
                                 / (3f * _lastDt);
                Vector3 vRel = env.WindAt(centre, time) - vCloth;
                float vn = Vector3.Dot(vRel, n);
                float area = 0.5f * twiceArea;
                Vector3 drag = n * (0.5f * rho * area * s.DragCoefficient * vn * MathF.Abs(vn));
                Vector3 vt = vRel - n * vn;
                Vector3 lift = vt * (0.5f * rho * area * s.LiftCoefficient * MathF.Abs(vn));
                Vector3 f = (drag + lift) / 3f;
                _forces[a] += f; _forces[b] += f; _forces[c] += f;
            }
        }

        // ---------- mesh helpers ----------
        public void RecomputeNormals()
        {
            Array.Clear(Normals, 0, Normals.Length);
            for (int t = 0; t < Triangles.Length; t += 3)
            {
                int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
                Vector3 n = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
                Normals[a] += n; Normals[b] += n; Normals[c] += n;
            }
            for (int k = 0; k < Normals.Length; k++) Normals[k] = VectorUtil.SafeNormalize(Normals[k], Vector3.UnitY);
        }

        public void ResetToRest()
        {
            Array.Copy(RestPositions, Positions, Positions.Length);
            Array.Copy(RestPositions, PreviousPositions, Positions.Length);
            for (int k = 0; k < ParticleCount; k++) if (IsPinned(k)) Positions[k] = PreviousPositions[k] = PinTargets[k];
            RecomputeNormals();
        }

        /// <summary>Current strain of a spring: (length − rest) / rest. Used by the debug overlay.</summary>
        public float Strain(in Spring s) => (Vector3.Distance(Positions[s.A], Positions[s.B]) - s.RestLength) / s.RestLength;

        public float TotalKineticEnergy(float dt)
        {
            float e = 0f;
            for (int k = 0; k < ParticleCount; k++)
            {
                if (InverseMass[k] == 0f) continue;
                Vector3 v = (Positions[k] - PreviousPositions[k]) / dt;
                e += 0.5f / InverseMass[k] * v.LengthSquared();
            }
            return e;
        }

        void BuildTriangles()
        {
            var tris = new List<int>((ResolutionX - 1) * (ResolutionY - 1) * 6);
            for (int j = 0; j < ResolutionY - 1; j++)
                for (int i = 0; i < ResolutionX - 1; i++)
                {
                    int a = Index(i, j), b = Index(i + 1, j), c = Index(i, j + 1), d = Index(i + 1, j + 1);
                    // alternate diagonals to avoid a directional bias in folds
                    if (((i + j) & 1) == 0) { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d); }
                    else { tris.Add(a); tris.Add(c); tris.Add(d); tris.Add(a); tris.Add(d); tris.Add(b); }
                }
            Triangles = tris.ToArray();
        }

        void BuildSprings()
        {
            Springs.Clear();
            for (int j = 0; j < ResolutionY; j++)
                for (int i = 0; i < ResolutionX; i++)
                {
                    int p = Index(i, j);
                    if (i + 1 < ResolutionX) AddSpring(p, Index(i + 1, j), SpringType.Structural);
                    if (j + 1 < ResolutionY) AddSpring(p, Index(i, j + 1), SpringType.Structural);
                    if (i + 1 < ResolutionX && j + 1 < ResolutionY)
                    {
                        AddSpring(p, Index(i + 1, j + 1), SpringType.Shear);
                        AddSpring(Index(i + 1, j), Index(i, j + 1), SpringType.Shear);
                    }
                    if (i + 2 < ResolutionX) AddSpring(p, Index(i + 2, j), SpringType.Bend);
                    if (j + 2 < ResolutionY) AddSpring(p, Index(i, j + 2), SpringType.Bend);
                }
        }

        void AddSpring(int a, int b, SpringType type) =>
            Springs.Add(new Spring(a, b, Vector3.Distance(RestPositions[a], RestPositions[b]), type));

        /// <summary>Distributes the cloth's mass (density × rest area) over its particles.</summary>
        public void RecomputeMasses()
        {
            var mass = new float[ParticleCount];
            for (int t = 0; t < Triangles.Length; t += 3)
            {
                int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
                float area = 0.5f * Vector3.Cross(RestPositions[b] - RestPositions[a], RestPositions[c] - RestPositions[a]).Length();
                float m = Settings.Density * area / 3f;
                mass[a] += m; mass[b] += m; mass[c] += m;
            }
            for (int k = 0; k < ParticleCount; k++)
                InverseMass[k] = IsPinned(k) || mass[k] <= 0f ? 0f : 1f / mass[k];
        }

        // ---------- replay ----------
        public int StateSize => ParticleCount * 6;

        public void WriteState(Span<float> dst)
        {
            for (int k = 0, o = 0; k < ParticleCount; k++, o += 6)
            {
                dst[o] = Positions[k].X; dst[o + 1] = Positions[k].Y; dst[o + 2] = Positions[k].Z;
                dst[o + 3] = PreviousPositions[k].X; dst[o + 4] = PreviousPositions[k].Y; dst[o + 5] = PreviousPositions[k].Z;
            }
        }

        public void ReadState(ReadOnlySpan<float> src)
        {
            for (int k = 0, o = 0; k < ParticleCount; k++, o += 6)
            {
                Positions[k] = new Vector3(src[o], src[o + 1], src[o + 2]);
                PreviousPositions[k] = new Vector3(src[o + 3], src[o + 4], src[o + 5]);
            }
            RecomputeNormals();
        }

        readonly Vector3[] _forces;
        bool[] _pinned;
        float _lastDt = 1f / 120f;
    }
}
