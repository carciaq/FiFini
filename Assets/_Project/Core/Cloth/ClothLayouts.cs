using System;
using System.Collections.Generic;
using System.Numerics;
using Fifini.Core.Math;
using Fifini.Core.Physics;
using Fifini.Core.SetPieces;

namespace Fifini.Core.Cloth
{
    /// <summary>Dimensions of the goal net. Defaults are the regulation values from <see cref="PitchGeometry"/>.</summary>
    public sealed class GoalNetSpec
    {
        /// <summary>Inside width between the posts, m.</summary>
        public float Width = PitchGeometry.GoalWidth;
        /// <summary>Height of the underside of the crossbar, m.</summary>
        public float Height = PitchGeometry.GoalHeight;
        /// <summary>Net depth behind the goal line at crossbar height / at the ground, m.</summary>
        public float DepthTop = PitchGeometry.GoalDepthTop;
        public float DepthBottom = PitchGeometry.GoalDepthBottom;
        /// <summary>Diameter of posts and crossbar; the net hangs from the back of the frame.</summary>
        public float FrameDiameter = PitchGeometry.PostDiameter;
        /// <summary>Simulation cell size, m (the visible mesh holes come from the texture, not from this).</summary>
        public float CellSize = 0.25f;
        /// <summary>How the top-back edge of the net is held: by a rear support bar (default), by the two
        /// stanchion corners only, or not at all.</summary>
        public NetBackSupport BackSupport = NetBackSupport.Bar;
        /// <summary>Pin the bottom edges to the ground (pegs).</summary>
        public bool PinGround = true;
    }

    public enum NetBackSupport { None, Corners, Bar }

    /// <summary>Particle groups of a generated goal net.</summary>
    public sealed class GoalNetLayout
    {
        public ClothMesh Mesh;
        /// <summary>Particles on the posts and the crossbar (frame perimeter).</summary>
        public int[] FramePins;
        /// <summary>Particles on the ground (bottom edges of back and sides).</summary>
        public int[] GroundPins;
        /// <summary>Top-back edge (rear support bar) or its two corners, per <see cref="GoalNetSpec.BackSupport"/>.</summary>
        public int[] SupportPins;
        public int BackPanel, LeftPanel, RightPanel, RoofPanel;
    }

    /// <summary>Ready-made cloth layouts used by the scene: the corner flag and the goal net.</summary>
    public static class ClothLayouts
    {
        /// <summary>
        /// Goal net as one welded cloth: back (slanted from the ground at DepthBottom to the roof at DepthTop), roof,
        /// and two trapezoidal sides. All panel normals point out of the goal. Coordinates follow the project
        /// convention: goal line at z = 0, net at z &lt; 0, posts at x = ±(Width + FrameDiameter) / 2.
        /// </summary>
        public static GoalNetLayout BuildGoalNet(GoalNetSpec spec = null)
        {
            spec ??= new GoalNetSpec();
            float r = spec.FrameDiameter * 0.5f;
            float xL = -(spec.Width * 0.5f + r), xR = spec.Width * 0.5f + r;
            float zF = -r, yT = spec.Height + r;
            float zBT = -MathF.Max(spec.DepthTop, r + 0.05f), zBB = -MathF.Max(spec.DepthBottom, r + 0.05f);

            var fl0 = new Vector3(xL, 0f, zF); var flt = new Vector3(xL, yT, zF);
            var fr0 = new Vector3(xR, 0f, zF); var frt = new Vector3(xR, yT, zF);
            var bl0 = new Vector3(xL, 0f, zBB); var blt = new Vector3(xL, yT, zBT);
            var br0 = new Vector3(xR, 0f, zBB); var brt = new Vector3(xR, yT, zBT);

            float cell = MathF.Max(0.05f, spec.CellSize);
            int nW = ClothMeshBuilder.SamplesFor(xR - xL, cell);
            int nH = ClothMeshBuilder.SamplesFor(Vector3.Distance(bl0, blt), cell);
            int nD = ClothMeshBuilder.SamplesFor(MathF.Max(zF - zBB, zF - zBT), cell);

            var b = new ClothMeshBuilder { WeldDistance = cell * 0.05f };
            // u → +X, v → up: normal cross(v, u) points to −Z (out of the goal).
            int back = b.AddQuadPanel(bl0, br0, blt, brt, nW, nH);
            // Left side: u front→back (−Z), v up: normal −X (out). Right side mirrored: flip.
            int left = b.AddQuadPanel(fl0, bl0, flt, blt, nD, nH);
            int right = b.AddQuadPanel(fr0, br0, frt, brt, nD, nH, flip: true);
            // Roof: u → +X, v front→back: cross(−Z, X) = −Y → flip so it points up.
            int roof = b.AddQuadPanel(flt, frt, blt, brt, nW, nD, flip: true);

            var frame = new SortedSet<int>();
            var ground = new SortedSet<int>();
            for (int j = 0; j < nH; j++) { frame.Add(b.PanelIndex(left, 0, j)); frame.Add(b.PanelIndex(right, 0, j)); }
            for (int i = 0; i < nW; i++) frame.Add(b.PanelIndex(roof, i, 0));
            if (spec.PinGround)
            {
                for (int i = 0; i < nW; i++) ground.Add(b.PanelIndex(back, i, 0));
                for (int i = 0; i < nD; i++) { ground.Add(b.PanelIndex(left, i, 0)); ground.Add(b.PanelIndex(right, i, 0)); }
                ground.ExceptWith(frame);
            }
            var support = new SortedSet<int>();
            if (spec.BackSupport == NetBackSupport.Bar)
                for (int i = 0; i < nW; i++) support.Add(b.PanelIndex(back, i, nH - 1));
            else if (spec.BackSupport == NetBackSupport.Corners)
            {
                support.Add(b.PanelIndex(back, 0, nH - 1));
                support.Add(b.PanelIndex(back, nW - 1, nH - 1));
            }

            return new GoalNetLayout
            {
                Mesh = b.Build(),
                FramePins = ToArray(frame),
                GroundPins = ToArray(ground),
                SupportPins = ToArray(support),
                BackPanel = back, LeftPanel = left, RightPanel = right, RoofPanel = roof,
            };
        }

        /// <summary>
        /// Creates the goal net cloth: pinned to the frame (and ground/supports per spec), face collisions on,
        /// a ground plane collider at y = <paramref name="groundHeight"/>.
        /// </summary>
        public static ClothSystem CreateGoalNet(string id, GoalNetSpec spec, ClothSettings settings,
                                                PhysicsEnvironment environment, float groundHeight = 0f)
        {
            var layout = BuildGoalNet(spec);
            return CreateGoalNet(id, layout, settings, environment, groundHeight);
        }

        public static ClothSystem CreateGoalNet(string id, GoalNetLayout layout, ClothSettings settings,
                                                PhysicsEnvironment environment, float groundHeight = 0f)
        {
            var cloth = new ClothSystem(id, layout.Mesh, settings ?? ClothPresets.GoalNet(), environment)
            {
                FaceCollisions = true,
                // The net's drag is small and the wind field varies over ~10 m and fractions of a second: refreshing
                // each triangle's sample every 8 steps (67 ms) instead of 4 halves the net's largest per-step cost.
                WindRefreshSteps = 8,
            };
            foreach (int k in layout.FramePins) cloth.Pin(k);
            foreach (int k in layout.GroundPins) cloth.Pin(k);
            foreach (int k in layout.SupportPins) cloth.Pin(k);
            var groups = new List<int[]> { layout.FramePins };
            if (layout.GroundPins.Length > 0) groups.Add(layout.GroundPins);
            if (layout.SupportPins.Length > 0) groups.Add(layout.SupportPins);
            cloth.SetTetherGroups(groups);
            cloth.Colliders.Add(new PlaneShape { Normal = Vector3.UnitY, Offset = groundHeight, Friction = 0.6f });
            return cloth;
        }

        /// <summary>
        /// Corner flag: a <paramref name="width"/> × <paramref name="height"/> cloth whose first column is pinned
        /// along the pole, from the top of the pole down. The pole is added as a capsule collider so the flag wraps
        /// around it. <paramref name="outward"/> is the horizontal direction the flag initially points to.
        /// </summary>
        public static ClothSystem CreateCornerFlag(string id, Vector3 poleBase, float poleHeight, float poleRadius,
                                                   float width, float height, int resolutionX, int resolutionY,
                                                   Vector3 outward, ClothSettings settings,
                                                   PhysicsEnvironment environment)
        {
            Vector3 dir = VectorUtil.SafeNormalize(new Vector3(outward.X, 0f, outward.Z), Vector3.UnitZ);
            float attach = poleRadius + (settings?.ParticleRadius ?? 0.005f) + 0.002f;
            Vector3 top = poleBase + new Vector3(0f, poleHeight, 0f) + dir * attach;
            var cloth = ClothSystem.CreateGrid(id, System.Math.Max(2, resolutionX), System.Math.Max(2, resolutionY), top,
                                               dir * width, new Vector3(0f, -height, 0f),
                                               settings ?? ClothPresets.NylonFlag(), environment);
            for (int j = 0; j < cloth.ResolutionY; j++) cloth.Pin(cloth.Index(0, j));
            cloth.Colliders.Add(new CapsuleShape
            {
                A = poleBase, B = poleBase + new Vector3(0f, poleHeight, 0f), Radius = poleRadius, Friction = 0.2f,
            });
            return cloth;
        }

        static int[] ToArray(SortedSet<int> set)
        {
            var a = new int[set.Count];
            set.CopyTo(a);
            return a;
        }
    }
}
