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
    /// Mass-spring cloth integrated with Verlet and solved with iterative (Gauss–Seidel) distance constraints,
    /// one per spring. Pinned particles (inverse mass 0) follow <see cref="SetPinTarget"/>.
    ///
    /// Per step: aerodynamic forces per triangle (drag along the normal + lift, relative to the wind, clamped so
    /// one step can never accelerate the cloth past the air) → Verlet with damping and a speed limit →
    /// <c>Iterations</c> × (springs, collisions) → Coulomb-style friction once per contact → contact events →
    /// normals. Sphere colliders can also collide with triangle faces (<see cref="FaceCollisions"/>), which keeps a
    /// fast ball from slipping through the holes between particles of a coarse net.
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

            ResolutionX = resolutionX;
            ResolutionY = resolutionY;
            Init(id, restPositions, settings, environment, out var positions, out var prev, out var rest, out var pins,
                 out var normals, out var invMass);
            Positions = positions; PreviousPositions = prev; RestPositions = rest; PinTargets = pins;
            Normals = normals; InverseMass = invMass;
            BuildGridTriangles();
            BuildGridSprings();
            FinishSetup();
        }

        /// <summary>Creates a cloth with arbitrary topology (see <see cref="ClothMeshBuilder"/>).</summary>
        public ClothSystem(string id, ClothMesh mesh, ClothSettings settings, PhysicsEnvironment environment)
        {
            if (mesh == null || mesh.Positions == null || mesh.Positions.Length < 3 || mesh.Triangles == null)
                throw new ArgumentException("ClothMesh needs positions and triangles.");
            int n = mesh.Positions.Length;
            bool grid = mesh.ResolutionX * mesh.ResolutionY == n && mesh.ResolutionX >= 1 && mesh.ResolutionY >= 1;
            ResolutionX = grid ? mesh.ResolutionX : n;
            ResolutionY = grid ? mesh.ResolutionY : 1;
            Init(id, mesh.Positions, settings, environment, out var positions, out var prev, out var rest, out var pins,
                 out var normals, out var invMass);
            Positions = positions; PreviousPositions = prev; RestPositions = rest; PinTargets = pins;
            Normals = normals; InverseMass = invMass;
            Triangles = (int[])mesh.Triangles.Clone();
            UVs = mesh.UVs != null && mesh.UVs.Length == n ? (Vector2[])mesh.UVs.Clone() : null;
            if (mesh.Springs != null) Springs.AddRange(mesh.Springs);
            FinishSetup();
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
            var c = new ClothSystem(id, resolutionX, resolutionY, pts, settings, environment);
            float lu = edgeU.Length(), lv = edgeV.Length();
            c.UVs = new Vector2[pts.Length];
            for (int j = 0; j < resolutionY; j++)
                for (int i = 0; i < resolutionX; i++)
                    c.UVs[c.Index(i, j)] = new Vector2(lu * i / (resolutionX - 1), lv * j / (resolutionY - 1));
            return c;
        }

        void Init(string id, Vector3[] restPositions, ClothSettings settings, PhysicsEnvironment environment,
                  out Vector3[] positions, out Vector3[] prev, out Vector3[] rest, out Vector3[] pins,
                  out Vector3[] normals, out float[] invMass)
        {
            ReplayId = id;
            Settings = settings ?? new ClothSettings();
            Environment = environment ?? new PhysicsEnvironment();
            int n = restPositions.Length;
            positions = (Vector3[])restPositions.Clone();
            prev = (Vector3[])restPositions.Clone();
            rest = (Vector3[])restPositions.Clone();
            pins = (Vector3[])restPositions.Clone();
            normals = new Vector3[n];
            invMass = new float[n];
            _forces = new Vector3[n];
            _mass = new float[n];
            _pinned = new bool[n];
            _contactCollider = new int[n];
            _contactNormal = new Vector3[n];
        }

        void FinishSetup()
        {
            RecomputeMasses();
            RebuildSpringCache();
            ComputeMaxEdge();
            RecomputeNormals();
        }

        // ---------- public state (read by renderers / debug views) ----------
        public string ReplayId { get; private set; }
        public int ResolutionX { get; }
        public int ResolutionY { get; }
        public int ParticleCount => Positions.Length;
        public Vector3[] Positions { get; }
        public Vector3[] PreviousPositions { get; }
        public Vector3[] RestPositions { get; }
        public Vector3[] Normals { get; }
        /// <summary>Texture coordinates of each particle in metres along the cloth (null if unknown).</summary>
        public Vector2[] UVs { get; private set; }
        /// <summary>0 for pinned particles.</summary>
        public float[] InverseMass { get; }
        /// <summary>Where each pinned particle is held. Update every frame for moving anchors.</summary>
        public Vector3[] PinTargets { get; }
        /// <summary>Triangle index list (3 indices per triangle); normals follow the right-hand rule.</summary>
        public int[] Triangles { get; private set; }
        /// <summary>Springs. After adding/removing springs call <see cref="MarkTopologyChanged"/> (count changes are
        /// detected automatically, in-place edits are not).</summary>
        public List<Spring> Springs { get; } = new List<Spring>();
        public List<ICollisionShape> Colliders { get; } = new List<ICollisionShape>();
        public ClothSettings Settings { get; set; }
        public PhysicsEnvironment Environment { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>Sphere colliders also collide with triangle faces (not only particles). Use for nets.</summary>
        public bool FaceCollisions { get; set; }

        /// <summary>
        /// The wind is sampled at each triangle every <c>WindRefreshSteps</c> steps (round-robin, a different slice
        /// each step). The noise field varies over metres and fractions of a second, so 2–4 is visually identical
        /// and saves most of the cost of sampling. 1 = every step.
        /// </summary>
        public int WindRefreshSteps { get; set; } = 4;

        /// <summary>
        /// Recompute <see cref="Normals"/> at the end of every step (default). Renderers that step several times per
        /// frame may turn this off and call <see cref="RecomputeNormals"/> once per frame instead.
        /// </summary>
        public bool RecomputeNormalsEachStep { get; set; } = true;

        /// <summary>Safety limit on particle speed, m/s (keeps extreme settings from exploding).</summary>
        public float MaxParticleSpeed { get; set; } = 60f;

        /// <summary>Number of steps in which a non-finite value was detected and the cloth was reset.</summary>
        public int RecoveryCount { get; private set; }

        /// <summary>
        /// Multiplier on <see cref="ClothSettings.Iterations"/> set by the quality preset (Stage D); the result is
        /// rounded and clamped to 1..64. The stiffness per iteration is rescaled, so the cloth keeps its stiffness.
        /// </summary>
        public float IterationScale { get; set; } = 1f;

        public int Index(int i, int j) => j * ResolutionX + i;

        /// <summary>
        /// Raised once per step for each (particle, collider) pair in contact: (particle index, collider, normal,
        /// normal speed). <c>normal</c> is the unit direction in which the collider pushed the particle (out of the
        /// shape); <c>normalSpeed</c> (m/s, ≥ 0) is the speed the collider imparted to the particle along it this
        /// step, so the momentum transferred is <c>mass × normalSpeed</c> (mass = 1 / InverseMass). The reaction on
        /// the collider is the opposite: <see cref="ClothBallCoupling"/> uses it to slow the ball.
        /// For a pinned particle (<see cref="IsPinned"/>) the cloth could not give way: the event is a rigid contact
        /// and <c>normalSpeed</c> is the penetration depth per step (only its direction is meaningful).
        /// </summary>
        public event Action<int, ICollisionShape, Vector3, float> Contact;

        /// <summary>Raised at the end of every simulated step with its dt (after contacts and normals).</summary>
        public event Action<float> Stepped;

        // ---------- pins ----------
        public void Pin(int index, bool pinned = true)
        {
            PinTargets[index] = Positions[index];
            _pinned[index] = pinned;
            InverseMass[index] = pinned || _mass[index] <= 0f ? 0f : 1f / _mass[index];
            _tethersDirty = true;
        }

        public bool IsPinned(int index) => _pinned[index];

        public void SetPinTarget(int index, Vector3 target) => PinTargets[index] = target;

        /// <summary>Call after editing <see cref="Springs"/> in place (rest lengths, types).</summary>
        public void MarkTopologyChanged() { _springCacheCount = -1; _tethersDirty = true; }

        // ---------- simulation ----------
        public void Step(float dt, float time)
        {
            if (!Enabled || dt <= 0f || !float.IsFinite(dt)) return;
            var s = Settings ?? (Settings = new ClothSettings());
            if (Environment == null) Environment = new PhysicsEnvironment();
            int n = ParticleCount;

            if (_springCacheCount != Springs.Count) RebuildSpringCache();
            if (_tethersDirty) RebuildTethers();
            if (s.Density != _massDensity) RecomputeMasses();
            EnsureColliderBuffers();

            ComputeAerodynamicForces(time, dt);

            float damp = MathF.Max(0f, 1f - MathF.Max(0f, s.Damping) * dt);
            float dt2 = dt * dt;
            float maxStep = MathF.Max(0.1f, MaxParticleSpeed) * dt;
            Vector3 g = Environment.Gravity;
            for (int k = 0; k < n; k++)
            {
                if (InverseMass[k] == 0f)
                {
                    PreviousPositions[k] = Positions[k];
                    Positions[k] = PinTargets[k];
                    continue;
                }
                Vector3 x = Positions[k];
                Vector3 v = (x - PreviousPositions[k]) * damp + (g + _forces[k] * InverseMass[k]) * dt2;
                float len2 = v.LengthSquared();
                if (len2 > maxStep * maxStep) v *= maxStep / MathF.Sqrt(len2);
                PreviousPositions[k] = x;
                Positions[k] = x + v;
            }

            PrepareCollisions(dt);

            float scaledIters = s.Iterations * (float.IsFinite(IterationScale) && IterationScale > 0f ? IterationScale : 1f);
            int iters = System.Math.Clamp((int)MathF.Round(scaledIters), 1, 64);
            _kType[0] = IterationStiffness(s.StructuralStiffness, iters);
            _kType[1] = IterationStiffness(s.ShearStiffness, iters);
            _kType[2] = IterationStiffness(s.BendStiffness, iters);
            bool tethers = s.TetherSlack >= 0f && _tetherCount > 0;
            float tetherScale = 1f + MathF.Max(0f, s.TetherSlack);
            for (int it = 0; it < iters; it++)
            {
                SolveSprings();
                if (tethers) SolveTethers(tetherScale);
                if (_activeColliders > 0) SolveCollisions(it, iters);
            }

            if (_activeColliders > 0)
            {
                ApplyFriction(dt);
                ReportContacts(dt);
            }

            if (!AllFinite())
            {
                RecoveryCount++;
                ResetToRest();
            }

            if (RecomputeNormalsEachStep) RecomputeNormals();
            StorePreviousColliderState();
            Stepped?.Invoke(dt);
        }

        static float IterationStiffness(float stiffness, int iterations)
        {
            if (!float.IsFinite(stiffness)) stiffness = 0f;
            stiffness = System.Math.Clamp(stiffness, 0f, 1f);
            return 1f - MathF.Pow(1f - stiffness, 1f / iterations);
        }

        void SolveSprings()
        {
            // Springs are cached sorted by type, so a type whose stiffness is negligible is skipped as a block.
            for (int type = 0; type < 3; type++)
            {
                float k = _kType[type];
                if (k < 1e-4f) continue;
                SolveSpringRange(_typeStart[type], _typeStart[type + 1], k);
            }
        }

        // Scalar code on purpose: in Unity's Mono runtime System.Numerics.Vector3 operators are not intrinsics.
        void SolveSpringRange(int from, int to, float k)
        {
            var pos = Positions;
            var w = InverseMass;
            var sa = _sa; var sb = _sb; var sr = _sr;
            for (int c = from; c < to; c++)
            {
                int a = sa[c], b = sb[c];
                float wa = w[a], wb = w[b];
                float ws = wa + wb;
                if (ws == 0f) continue;
                ref Vector3 pa = ref pos[a];
                ref Vector3 pb = ref pos[b];
                float dx = pb.X - pa.X, dy = pb.Y - pa.Y, dz = pb.Z - pa.Z;
                float len2 = dx * dx + dy * dy + dz * dz;
                if (len2 < 1e-12f) continue;
                float len = MathF.Sqrt(len2);
                float f = (len - sr[c]) / (len * ws) * k;
                dx *= f; dy *= f; dz *= f;
                pa.X += dx * wa; pa.Y += dy * wa; pa.Z += dz * wa;
                pb.X -= dx * wb; pb.Y -= dy * wb; pb.Z -= dz * wb;
            }
        }

        /// <summary>
        /// Groups of pinned particles for the long-range attachments (see <see cref="ClothSettings.TetherSlack"/>).
        /// Every free particle is tethered to its nearest pin (distance along the cloth) in each group, so with
        /// several groups on different sides (net: frame, ground pegs, rear support) it cannot swing around one edge.
        /// Null or empty = one group with all pinned particles.
        /// </summary>
        public void SetTetherGroups(IReadOnlyList<int[]> groups)
        {
            _tetherGroups = groups == null || groups.Count == 0 ? null : new List<int[]>(groups);
            _tethersDirty = true;
        }

        void SolveTethers(float scale)
        {
            var pos = Positions;
            var w = InverseMass;
            var tp = _tetherParticle; var ta = _tetherAnchor; var tl = _tetherLength;
            for (int i = 0; i < _tetherCount; i++)
            {
                int k = tp[i];
                if (w[k] == 0f) continue;
                ref Vector3 p = ref pos[k];
                Vector3 q = pos[ta[i]];
                float dx = p.X - q.X, dy = p.Y - q.Y, dz = p.Z - q.Z;
                float max = tl[i] * scale;
                float len2 = dx * dx + dy * dy + dz * dz;
                if (len2 <= max * max) continue;
                float f = max / MathF.Sqrt(len2);
                p.X = q.X + dx * f; p.Y = q.Y + dy * f; p.Z = q.Z + dz * f;
            }
        }

        /// <summary>
        /// Multi-source Dijkstra over the spring graph (rest lengths) from the pins of each tether group: each free
        /// particle gets its nearest pin of the group and the rest distance along the cloth to it.
        /// </summary>
        void RebuildTethers()
        {
            _tethersDirty = false;
            int n = ParticleCount;
            var adjStart = new int[n + 1];
            for (int c = 0; c < _springCacheCount; c++)
            {
                if (_st[c] == (byte)SpringType.Bend) continue;
                adjStart[_sa[c] + 1]++; adjStart[_sb[c] + 1]++;
            }
            for (int k = 0; k < n; k++) adjStart[k + 1] += adjStart[k];
            var fill = (int[])adjStart.Clone();
            var adj = new int[adjStart[n]];
            var adjLen = new float[adjStart[n]];
            for (int c = 0; c < _springCacheCount; c++)
            {
                if (_st[c] == (byte)SpringType.Bend) continue;
                int a = _sa[c], b = _sb[c];
                adj[fill[a]] = b; adjLen[fill[a]++] = _sr[c];
                adj[fill[b]] = a; adjLen[fill[b]++] = _sr[c];
            }

            var groups = new List<int[]>();
            if (_tetherGroups != null) groups.AddRange(_tetherGroups);
            else
            {
                var all = new List<int>();
                for (int k = 0; k < n; k++) if (_pinned[k]) all.Add(k);
                groups.Add(all.ToArray());
            }

            var particles = new List<int>();
            var anchors = new List<int>();
            var lengths = new List<float>();
            var dist = new float[n];
            var anchor = new int[n];
            var heap = new SortedSet<(float, int)>();
            foreach (var group in groups)
            {
                if (group == null) continue;
                for (int k = 0; k < n; k++) { dist[k] = float.PositiveInfinity; anchor[k] = -1; }
                heap.Clear();
                foreach (int p in group)
                {
                    if (p < 0 || p >= n || !_pinned[p] || dist[p] == 0f) continue;
                    dist[p] = 0f; anchor[p] = p; heap.Add((0f, p));
                }
                while (heap.Count > 0)
                {
                    var (d, k) = heap.Min;
                    heap.Remove(heap.Min);
                    for (int e = adjStart[k]; e < adjStart[k + 1]; e++)
                    {
                        int m = adj[e];
                        float nd = d + adjLen[e];
                        if (nd >= dist[m]) continue;
                        if (float.IsFinite(dist[m])) heap.Remove((dist[m], m));
                        dist[m] = nd;
                        anchor[m] = anchor[k];
                        heap.Add((nd, m));
                    }
                }
                for (int k = 0; k < n; k++)
                {
                    if (_pinned[k] || anchor[k] < 0) continue;
                    particles.Add(k); anchors.Add(anchor[k]); lengths.Add(dist[k]);
                }
            }
            _tetherParticle = particles.ToArray();
            _tetherAnchor = anchors.ToArray();
            _tetherLength = lengths.ToArray();
            _tetherCount = _tetherParticle.Length;
        }

        // ---------- collisions ----------
        void EnsureColliderBuffers()
        {
            int cc = Colliders.Count;
            int n = ParticleCount;
            if (_push == null || _push.Length < cc * n)
            {
                _push = new Vector3[System.Math.Max(1, cc) * n];
                _pushTouched = new bool[_push.Length];
            }
            while (_candidates.Count < cc) _candidates.Add(new List<int>());
            while (_triCandidates.Count < cc) _triCandidates.Add(new List<int>());
            while (_prevCentres.Count < cc) _prevCentres.Add(new Vector3(float.NaN, 0f, 0f));
            while (_colliderAll.Count < cc) _colliderAll.Add(false);
            while (_colliderFace.Count < cc) _colliderFace.Add(false);
            while (_prevShape.Count < cc) _prevShape.Add(null);
        }

        /// <summary>Broad phase once per step: which particles (and triangles) each collider can possibly touch.</summary>
        void PrepareCollisions(float dt)
        {
            _activeColliders = 0;
            int cc = Colliders.Count;
            int n = ParticleCount;
            float r = MathF.Max(0f, Settings.ParticleRadius);
            for (int k = 0; k < n; k++) _contactCollider[k] = -1;

            for (int c = 0; c < cc; c++)
            {
                var shape = Colliders[c];
                var cand = _candidates[c];
                var tris = _triCandidates[c];
                cand.Clear();
                tris.Clear();
                _colliderAll[c] = false;
                _colliderFace[c] = false;
                if (shape == null) continue;
                _activeColliders++;

                if (shape is SphereShape sphere)
                {
                    if (!ReferenceEquals(_prevShape[c], shape) || !VectorUtil.IsFinite(_prevCentres[c]))
                        _prevCentres[c] = sphere.Center - sphere.Velocity * dt;
                    float travel = Vector3.Distance(sphere.Center, _prevCentres[c]);
                    float reach = sphere.Radius + r + travel + MaxParticleSpeed * dt + 0.05f;
                    float reach2 = reach * reach;
                    for (int k = 0; k < n; k++)
                        if (InverseMass[k] != 0f && Vector3.DistanceSquared(Positions[k], sphere.Center) <= reach2)
                            cand.Add(k);

                    if (FaceCollisions)
                    {
                        _colliderFace[c] = true;
                        float triReach = reach + _maxEdge;
                        float triReach2 = triReach * triReach;
                        var tri = Triangles;
                        for (int t = 0; t < tri.Length; t += 3)
                        {
                            Vector3 centre = (Positions[tri[t]] + Positions[tri[t + 1]] + Positions[tri[t + 2]]) * (1f / 3f);
                            if (Vector3.DistanceSquared(centre, sphere.Center) <= triReach2) tris.Add(t);
                        }
                    }
                }
                else if (shape is CapsuleShape capsule)
                {
                    float reach = capsule.Radius + r + MaxParticleSpeed * dt + 0.05f;
                    Vector3 lo = Vector3.Min(capsule.A, capsule.B) - new Vector3(reach);
                    Vector3 hi = Vector3.Max(capsule.A, capsule.B) + new Vector3(reach);
                    for (int k = 0; k < n; k++)
                    {
                        if (InverseMass[k] == 0f) continue;
                        Vector3 p = Positions[k];
                        if (p.X >= lo.X && p.Y >= lo.Y && p.Z >= lo.Z && p.X <= hi.X && p.Y <= hi.Y && p.Z <= hi.Z)
                            cand.Add(k);
                    }
                }
                else
                {
                    _colliderAll[c] = true; // planes and unknown shapes: test every free particle
                }
            }
        }

        void SolveCollisions(int iteration, int iterations)
        {
            int cc = Colliders.Count;
            int n = ParticleCount;
            float r = MathF.Max(0f, Settings.ParticleRadius);
            for (int c = 0; c < cc; c++)
            {
                var shape = Colliders[c];
                if (shape == null) continue;
                if (_colliderFace[c])
                {
                    // Sweep the sphere from where it was at the previous step to where it is now across the
                    // iterations (continuous collision): the cloth is pushed in small increments and a fast ball
                    // never ends up deep behind the cloth within one solve.
                    var sphere = (SphereShape)shape;
                    Vector3 from = _prevCentres[c];
                    Vector3 c1 = Vector3.Lerp(from, sphere.Center, (iteration + 1) / (float)iterations);
                    SolveSphereFaces(c, sphere.Radius, r, c1, from, Vector3.Distance(from, sphere.Center));
                    continue;
                }
                if (_colliderAll[c])
                {
                    if (shape is PlaneShape plane)
                    {
                        // Inlined plane test (the ground under the net touches every particle every iteration).
                        Vector3 pn = plane.Normal;
                        float off = plane.Offset + r;
                        var pos = Positions;
                        for (int k = 0; k < n; k++)
                        {
                            if (InverseMass[k] == 0f) continue;
                            ref Vector3 p = ref pos[k];
                            float depth = off - (pn.X * p.X + pn.Y * p.Y + pn.Z * p.Z);
                            if (!(depth > 0f)) continue;
                            Vector3 delta = pn * depth;
                            p += delta;
                            AddPush(c, k, delta, pn);
                        }
                    }
                    else
                    {
                        for (int k = 0; k < n; k++)
                            if (InverseMass[k] != 0f) CollideParticle(c, k, shape, r);
                    }
                }
                else
                {
                    var cand = _candidates[c];
                    for (int i = 0; i < cand.Count; i++) CollideParticle(c, cand[i], shape, r);
                }
            }
        }

        void CollideParticle(int c, int k, ICollisionShape shape, float r)
        {
            if (!shape.Intersect(Positions[k], r, out var nrm, out var depth)) return;
            if (!(depth > 0f) || !float.IsFinite(depth)) return;
            Vector3 delta = nrm * depth;
            Positions[k] += delta;
            AddPush(c, k, delta, nrm);
        }

        /// <summary>
        /// Sphere vs triangles. A triangle whose plane the sphere reaches is pushed out along its normal, on the side
        /// the sphere came from in the previous step (so a sphere that crossed the plane within one step still drags
        /// the cloth instead of tunnelling). Vertices move in proportion to their barycentric weight and inverse mass.
        /// </summary>
        void SolveSphereFaces(int c, float sphereRadius, float r, Vector3 centre, Vector3 startCentre, float travel)
        {
            var tris = _triCandidates[c];
            float radius = sphereRadius + r;
            var tri = Triangles;
            var w = InverseMass;
            for (int i = 0; i < tris.Count; i++)
            {
                int t = tris[i];
                int a = tri[t], b = tri[t + 1], cI = tri[t + 2];
                float wa = w[a], wb = w[b], wc = w[cI];
                if (wa + wb + wc == 0f) continue;
                Vector3 pa = Positions[a], pb = Positions[b], pc = Positions[cI];
                Vector3 cross = Vector3.Cross(pb - pa, pc - pa);
                float len = cross.Length();
                if (len < 1e-9f) continue;
                Vector3 nrm = cross / len;

                bool inside = ClosestPointOnTriangle(centre, pa, pb, pc, out Vector3 q, out float u, out float v, out float wq);
                float sd = Vector3.Dot(centre - pa, nrm);
                // Side the sphere was on at the start of the step, judged against the triangle as it was then
                // (a triangle hinged on pinned particles may rotate past the sphere during the solve).
                Vector3 qa = PreviousPositions[a];
                Vector3 n0 = Vector3.Cross(PreviousPositions[b] - qa, PreviousPositions[cI] - qa);
                float sdStart = Vector3.Dot(startCentre - qa, n0);
                float side = MathF.Abs(sdStart) > 1e-9f ? MathF.Sign(sdStart) : (sd >= 0f ? 1f : -1f);
                float planeDist = sd * side; // < 0: the centre crossed the plane since the previous step
                // Ignore triangles far behind the sphere (not crossed in this step).
                if (planeDist < -(radius + travel)) continue;
                Vector3 pushDir;
                float depth;
                if (inside)
                {
                    depth = radius - planeDist;
                    pushDir = -nrm * side;
                }
                else
                {
                    Vector3 d = centre - q;
                    float dist = d.Length();
                    if (dist < 1e-9f) continue;
                    if (planeDist < 0f)
                    {
                        if (dist > radius + travel) continue; // plane crossed far from this triangle
                        // Crossed near an edge: drag the edge behind the centre instead of pushing it forward.
                        depth = radius + dist;
                        pushDir = d / dist;
                    }
                    else
                    {
                        depth = radius - dist;
                        pushDir = -d / dist;
                    }
                }
                if (!(depth > 0f)) continue;

                float sw = wa * u * u + wb * v * v + wc * wq * wq;
                if (sw < 1e-12f)
                {
                    // The contact point is on pinned particles only (frame, pegs): the cloth cannot give way. Report
                    // it as a rigid contact on the nearest pinned vertex so the collider (ball) can be stopped.
                    int pk = u >= v && u >= wq ? a : (v >= wq ? b : cI);
                    if (_pinned[pk]) AddPush(c, pk, pushDir * depth, pushDir);
                    continue;
                }
                float lambda = depth / sw;
                if (wa != 0f && u > 0f) { Vector3 dA = pushDir * (lambda * wa * u); Positions[a] += dA; AddPush(c, a, dA, pushDir); }
                if (wb != 0f && v > 0f) { Vector3 dB = pushDir * (lambda * wb * v); Positions[b] += dB; AddPush(c, b, dB, pushDir); }
                if (wc != 0f && wq > 0f) { Vector3 dC = pushDir * (lambda * wc * wq); Positions[cI] += dC; AddPush(c, cI, dC, pushDir); }
            }
        }

        void AddPush(int c, int k, Vector3 delta, Vector3 normal)
        {
            int slot = c * ParticleCount + k;
            if (!_pushTouched[slot]) { _pushTouched[slot] = true; _touched.Add(slot); }
            _push[slot] += delta;
            _contactCollider[k] = c;
            _contactNormal[k] = normal;
        }

        /// <summary>Removes part of the tangential motion relative to the collider surface, once per step.</summary>
        void ApplyFriction(float dt)
        {
            for (int i = 0; i < _touched.Count; i++)
            {
                int k = _touched[i] % ParticleCount;
                int c = _contactCollider[k];
                if (c < 0 || InverseMass[k] == 0f) continue;
                _contactCollider[k] = -2; // handled
                var shape = Colliders[c];
                float mu = System.Math.Clamp(shape.Friction, 0f, 1f);
                if (mu <= 0f) continue;
                Vector3 nrm = _contactNormal[k];
                Vector3 vel = (Positions[k] - PreviousPositions[k]) - shape.SurfaceVelocity(Positions[k]) * dt;
                Vector3 vt = vel - nrm * Vector3.Dot(vel, nrm);
                PreviousPositions[k] += vt * mu;
            }
        }

        void ReportContacts(float dt)
        {
            int n = ParticleCount;
            var handler = Contact;
            for (int i = 0; i < _touched.Count; i++)
            {
                int slot = _touched[i];
                Vector3 push = _push[slot];
                _push[slot] = Vector3.Zero;
                _pushTouched[slot] = false;
                if (handler == null) continue;
                float len = push.Length();
                if (len < 1e-9f) continue;
                int c = slot / n, k = slot - c * n;
                handler(k, Colliders[c], push / len, len / dt);
            }
            _touched.Clear();
        }

        void StorePreviousColliderState()
        {
            for (int c = 0; c < Colliders.Count; c++)
            {
                var shape = Colliders[c];
                _prevShape[c] = shape;
                if (shape is SphereShape sphere) _prevCentres[c] = sphere.Center;
            }
        }

        /// <summary>Ericson, Real-Time Collision Detection §5.1.5. Returns true if the closest point is in the face
        /// interior; (u, v, w) are the barycentric weights of a, b, c.</summary>
        static bool ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 q,
                                           out float u, out float v, out float w)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { q = a; u = 1f; v = 0f; w = 0f; return false; }
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { q = b; u = 0f; v = 1f; w = 0f; return false; }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float t = d1 / (d1 - d3);
                q = a + ab * t; u = 1f - t; v = t; w = 0f; return false;
            }
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { q = c; u = 0f; v = 0f; w = 1f; return false; }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float t = d2 / (d2 - d6);
                q = a + ac * t; u = 1f - t; v = 0f; w = t; return false;
            }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                float t = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                q = b + (c - b) * t; u = 0f; v = 1f - t; w = t; return false;
            }
            float denom = 1f / (va + vb + vc);
            v = vb * denom; w = vc * denom; u = 1f - v - w;
            q = a + ab * v + ac * w;
            return true;
        }

        // ---------- aerodynamics ----------
        void ComputeAerodynamicForces(float time, float dt)
        {
            Array.Clear(_forces, 0, _forces.Length);
            var s = Settings;
            var env = Environment;
            float rho = MathF.Max(0f, env.AirDensity * env.DragMultiplier);
            float cd = s.DragCoefficient, cl = s.LiftCoefficient;
            if (rho <= 0f || (cd == 0f && cl == 0f)) return;
            float density = MathF.Max(1e-4f, s.Density);
            float invDt = 1f / dt;
            var tri = Triangles;
            int triCount = tri.Length / 3;
            if (_windCache == null || _windCache.Length != triCount) { _windCache = new Vector3[triCount]; _windValid = false; }
            if (WindRefreshSteps < 1) WindRefreshSteps = 1;
            bool refreshAll = !_windValid || WindRefreshSteps == 1;
            _windCursor = (_windCursor + 1) % WindRefreshSteps;
            _windValid = true;
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                Vector3 pa = Positions[a], pb = Positions[b], pc = Positions[c];
                Vector3 cross = Vector3.Cross(pb - pa, pc - pa);
                float twiceArea = cross.Length();
                if (twiceArea < VectorUtil.Epsilon) continue;
                Vector3 n = cross / twiceArea;
                Vector3 centre = (pa + pb + pc) * (1f / 3f);
                Vector3 vCloth = ((pa - PreviousPositions[a]) + (pb - PreviousPositions[b]) + (pc - PreviousPositions[c]))
                                 * (invDt / 3f);
                int ti = t / 3;
                if (refreshAll || (ti % WindRefreshSteps) == _windCursor) _windCache[ti] = env.WindAt(centre, time);
                Vector3 vRel = _windCache[ti] - vCloth;
                if (!VectorUtil.IsFinite(vRel)) continue;
                float vn = Vector3.Dot(vRel, n);
                float area = 0.5f * twiceArea;
                Vector3 drag = n * (0.5f * rho * area * cd * vn * MathF.Abs(vn));
                Vector3 vt = vRel - n * vn;
                Vector3 lift = vt * (0.5f * rho * area * cl * MathF.Abs(vn));
                Vector3 f = drag + lift;

                // Stability clamp (semi-implicit limit): one step of this force must not change the triangle's
                // velocity by more than its speed relative to the air, otherwise light cloth in strong wind
                // overshoots the air speed and oscillates. Mass of the triangle = areal density × area.
                float fLen = f.Length();
                float maxF = density * area * vRel.Length() * invDt;
                if (fLen > maxF && fLen > 0f) f *= maxF / fLen;

                f *= 1f / 3f;
                _forces[a] += f; _forces[b] += f; _forces[c] += f;
            }
        }

        // ---------- mesh helpers ----------
        public void RecomputeNormals()
        {
            Array.Clear(Normals, 0, Normals.Length);
            var tri = Triangles;
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                Vector3 n = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
                Normals[a] += n; Normals[b] += n; Normals[c] += n;
            }
            for (int k = 0; k < Normals.Length; k++) Normals[k] = VectorUtil.SafeNormalize(Normals[k], Vector3.UnitY);
        }

        public void ResetToRest()
        {
            Array.Copy(RestPositions, Positions, Positions.Length);
            Array.Copy(RestPositions, PreviousPositions, Positions.Length);
            for (int k = 0; k < ParticleCount; k++)
                if (IsPinned(k))
                {
                    if (!VectorUtil.IsFinite(PinTargets[k])) PinTargets[k] = RestPositions[k];
                    Positions[k] = PreviousPositions[k] = PinTargets[k];
                }
            for (int c = 0; c < _prevCentres.Count; c++) _prevCentres[c] = new Vector3(float.NaN, 0f, 0f);
            RecomputeNormals();
        }

        /// <summary>
        /// Moves the whole cloth (positions, rest pose, pin targets and the built-in collider types) by a rigid
        /// transform, e.g. from the local space it was built in to the world. Scale must be 1: rest lengths keep.
        /// </summary>
        public void ApplyRigidTransform(Matrix4x4 m)
        {
            for (int k = 0; k < ParticleCount; k++)
            {
                Positions[k] = Vector3.Transform(Positions[k], m);
                PreviousPositions[k] = Vector3.Transform(PreviousPositions[k], m);
                RestPositions[k] = Vector3.Transform(RestPositions[k], m);
                PinTargets[k] = Vector3.Transform(PinTargets[k], m);
            }
            foreach (var shape in Colliders)
            {
                switch (shape)
                {
                    case PlaneShape plane:
                        Vector3 point = Vector3.Transform(plane.Normal * plane.Offset, m);
                        plane.Normal = VectorUtil.SafeNormalize(Vector3.TransformNormal(plane.Normal, m), Vector3.UnitY);
                        plane.Offset = Vector3.Dot(plane.Normal, point);
                        break;
                    case SphereShape sphere:
                        sphere.Center = Vector3.Transform(sphere.Center, m);
                        break;
                    case CapsuleShape capsule:
                        capsule.A = Vector3.Transform(capsule.A, m);
                        capsule.B = Vector3.Transform(capsule.B, m);
                        break;
                }
            }
            for (int c = 0; c < _prevCentres.Count; c++) _prevCentres[c] = new Vector3(float.NaN, 0f, 0f);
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

        /// <summary>Mass of particle k, kg (also for pinned ones, from the rest area).</summary>
        public float ParticleMass(int k) => _mass[k];

        /// <summary>Total mass of the cloth, kg.</summary>
        public float TotalMass
        {
            get { float m = 0f; for (int k = 0; k < _mass.Length; k++) m += _mass[k]; return m; }
        }

        bool AllFinite()
        {
            for (int k = 0; k < Positions.Length; k++)
                if (!VectorUtil.IsFinite(Positions[k]) || !VectorUtil.IsFinite(PreviousPositions[k])) return false;
            return true;
        }

        void BuildGridTriangles()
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

        void BuildGridSprings()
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

        void RebuildSpringCache()
        {
            int m = Springs.Count;
            if (_sa == null || _sa.Length < m)
            {
                _sa = new int[m]; _sb = new int[m]; _sr = new float[m]; _st = new byte[m];
            }
            // Stable order: all structural, then shear, then bend (Gauss–Seidel order inside a type is kept).
            int o = 0;
            for (int type = 0; type < 3; type++)
            {
                _typeStart[type] = o;
                for (int c = 0; c < m; c++)
                {
                    var sp = Springs[c];
                    if (System.Math.Min(2, (int)sp.Type) != type) continue;
                    _sa[o] = sp.A; _sb[o] = sp.B; _sr[o] = sp.RestLength; _st[o] = (byte)type;
                    o++;
                }
            }
            _typeStart[3] = o;
            _springCacheCount = m;
            _tethersDirty = true;
        }

        void ComputeMaxEdge()
        {
            float max = 0f;
            var tri = Triangles;
            for (int t = 0; t < tri.Length; t += 3)
            {
                Vector3 a = RestPositions[tri[t]], b = RestPositions[tri[t + 1]], c = RestPositions[tri[t + 2]];
                max = MathF.Max(max, MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a))));
            }
            _maxEdge = max * 1.5f; // allow for stretching
        }

        /// <summary>Distributes the cloth's mass (density × rest area) over its particles.</summary>
        public void RecomputeMasses()
        {
            Array.Clear(_mass, 0, _mass.Length);
            float density = Settings.Density;
            var tri = Triangles;
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                float area = 0.5f * Vector3.Cross(RestPositions[b] - RestPositions[a], RestPositions[c] - RestPositions[a]).Length();
                float m = density * area / 3f;
                _mass[a] += m; _mass[b] += m; _mass[c] += m;
            }
            for (int k = 0; k < ParticleCount; k++)
                InverseMass[k] = IsPinned(k) || !(_mass[k] > 0f) ? 0f : 1f / _mass[k];
            _massDensity = density;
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
            for (int c = 0; c < _prevCentres.Count; c++) _prevCentres[c] = new Vector3(float.NaN, 0f, 0f);
            RecomputeNormals();
        }

        // ---------- internals ----------
        Vector3[] _forces;
        float[] _mass;
        bool[] _pinned;
        float _massDensity = float.NaN;
        float _maxEdge;

        // spring cache (structure of arrays; Springs list stays the public source of truth)
        int[] _sa, _sb;
        float[] _sr;
        byte[] _st;
        int _springCacheCount = -1;

        // long-range attachments
        int[] _tetherParticle, _tetherAnchor;
        float[] _tetherLength;
        List<int[]> _tetherGroups;
        int _tetherCount;
        bool _tethersDirty = true;
        readonly float[] _kType = new float[3];
        readonly int[] _typeStart = new int[4];

        // wind cache (per triangle, refreshed round-robin: the wind field changes over metres and seconds)
        Vector3[] _windCache;
        int _windCursor;
        bool _windValid;

        // collision buffers
        int _activeColliders;
        Vector3[] _push;
        bool[] _pushTouched;
        readonly List<int> _touched = new List<int>();
        int[] _contactCollider;
        Vector3[] _contactNormal;
        readonly List<List<int>> _candidates = new List<List<int>>();
        readonly List<List<int>> _triCandidates = new List<List<int>>();
        readonly List<Vector3> _prevCentres = new List<Vector3>();
        readonly List<ICollisionShape> _prevShape = new List<ICollisionShape>();
        readonly List<bool> _colliderAll = new List<bool>();
        readonly List<bool> _colliderFace = new List<bool>();
    }
}
