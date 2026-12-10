using Fifini.Core.SetPieces;
using Fifini.Runtime.Stadium;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools.Stadium
{
    /// <summary>
    /// B4 · 120: goal frame (round 0.12 m posts and crossbar, white, slightly metallic) registered as
    /// <see cref="SceneKeys.GoalFrame"/>, back stanchions that carry the net (B1 pins the net to them), the goal at
    /// the far end (decoration), and static corner flags at the three corners that are not simulated
    /// (B1 builds the cloth flag at <see cref="PitchGeometry.CornerPositiveX"/>).
    /// </summary>
    public sealed class GoalFrameBuildStep : ISceneBuildStep
    {
        public int Order => 120;
        public string Name => "B4 Goal frame, net supports, corner poles";

        const float SupportRadius = 0.022f;

        public void Build(SceneBuildContext ctx)
        {
            var white = SceneAssets.LitMaterial("GoalFrame", new Color(0.93f, 0.93f, 0.92f), 0.3f, 0.65f);
            var steel = SceneAssets.LitMaterial("NetSupport", new Color(0.55f, 0.57f, 0.6f), 0.8f, 0.5f);

            var frame = BuildGoal("GoalFrame", ctx.Goal, white, steel, keepColliders: true);
            SceneAssets.MarkStatic(frame);   // G1d: the frame never moves (B1 reads the stanchion positions only)
            ctx.Register(SceneKeys.GoalFrame, frame);

            // Far goal (decoration only): rotated 180° about Y at the other goal line.
            var far = BuildGoal("Far Goal", ctx.Props, white, steel, keepColliders: false);
            far.transform.localPosition = new Vector3(0f, 0f, StadiumLayout.PitchLength);
            far.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            SceneAssets.MarkStatic(far);

            BuildCornerFlags(ctx);
        }

        /// <summary>Goal at the origin, mouth facing +Z, net space toward −Z.</summary>
        static GameObject BuildGoal(string name, Transform parent, Material white, Material steel, bool keepColliders)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            float r = PitchGeometry.PostDiameter * 0.5f;
            float postX = PitchGeometry.GoalWidth * 0.5f + r;               // inside of posts at ±GoalWidth/2
            float barY = PitchGeometry.GoalHeight + r;                      // underside of bar at GoalHeight
            float top = PitchGeometry.GoalHeight + PitchGeometry.PostDiameter;

            // Posts on the goal line (same width as the line, centred on it).
            SceneAssets.Tube("Post Left", root.transform, new Vector3(-postX, 0f, 0f), new Vector3(-postX, top, 0f), r, white, keepColliders);
            SceneAssets.Tube("Post Right", root.transform, new Vector3(postX, 0f, 0f), new Vector3(postX, top, 0f), r, white, keepColliders);
            SceneAssets.Tube("Crossbar", root.transform, new Vector3(-postX - r, barY, 0f), new Vector3(postX + r, barY, 0f), r, white, keepColliders);
            // Rounded joints where the bar meets the posts.
            foreach (float sx in new[] { -1f, 1f })
            {
                var joint = SceneAssets.Primitive(PrimitiveType.Sphere, "Joint", root.transform, white);
                joint.transform.localPosition = new Vector3(sx * postX, barY, 0f);
                joint.transform.localScale = Vector3.one * PitchGeometry.PostDiameter;
            }

            // Net supports: from the top of each post back along the roof, then down to the ground frame.
            var supports = new GameObject("Net Supports");
            supports.transform.SetParent(root.transform, false);
            float zTop = -PitchGeometry.GoalDepthTop, zBottom = -PitchGeometry.GoalDepthBottom;
            float yTop = barY, yGround = SupportRadius;
            foreach (float sx in new[] { -1f, 1f })
            {
                float x = sx * postX;
                SceneAssets.Tube("Roof Bar", supports.transform, new Vector3(x, yTop, -r), new Vector3(x, yTop, zTop), SupportRadius, steel);
                SceneAssets.Tube("Back Stanchion", supports.transform, new Vector3(x, yTop, zTop), new Vector3(x, yGround, zBottom), SupportRadius, steel);
                SceneAssets.Tube("Ground Side Bar", supports.transform, new Vector3(x, yGround, -r), new Vector3(x, yGround, zBottom), SupportRadius, steel);
                var elbow = SceneAssets.Primitive(PrimitiveType.Sphere, "Elbow", supports.transform, steel);
                elbow.transform.localPosition = new Vector3(x, yTop, zTop);
                elbow.transform.localScale = Vector3.one * SupportRadius * 2f;
            }
            SceneAssets.Tube("Roof Back Bar", supports.transform, new Vector3(-postX, yTop, zTop), new Vector3(postX, yTop, zTop), SupportRadius, steel);
            SceneAssets.Tube("Ground Back Bar", supports.transform, new Vector3(-postX, yGround, zBottom), new Vector3(postX, yGround, zBottom), SupportRadius, steel);

            foreach (var rend in root.GetComponentsInChildren<Renderer>())
                rend.shadowCastingMode = ShadowCastingMode.On;
            return root;
        }

        static void BuildCornerFlags(SceneBuildContext ctx)
        {
            var poleMat = SceneAssets.LitMaterial("CornerPole", new Color(0.95f, 0.85f, 0.15f), 0f, 0.5f);
            var flagMat = SceneAssets.LitMaterial("CornerFlagStatic", new Color(0.9f, 0.18f, 0.12f), 0f, 0.25f,
                SceneAssets.DoubleSided);
            var flagMesh = BuildFlagMesh();
            var parent = new GameObject("Corner Flags (static)");
            parent.transform.SetParent(ctx.Props, false);

            var simulated = PitchGeometry.CornerPositiveX;
            foreach (var corner in StadiumLayout.CornerPositions)
            {
                if (Mathf.Abs(corner.x - simulated.X) < 0.01f && Mathf.Abs(corner.z - simulated.Z) < 0.01f)
                    continue; // B1's cloth flag
                var pole = new GameObject($"Corner Flag ({corner.x:0}, {corner.z:0})");
                pole.transform.SetParent(parent.transform, false);
                pole.transform.localPosition = corner;
                SceneAssets.Tube("Pole", pole.transform, Vector3.zero, Vector3.up * PitchGeometry.CornerFlagHeight, 0.018f, poleMat);
                var flag = SceneAssets.MeshObject("Flag", pole.transform, flagMesh, flagMat);
                flag.transform.localPosition = new Vector3(0f, PitchGeometry.CornerFlagHeight - 0.36f, 0f);
                // Point the flag away from the pitch centre, as if blown outward.
                Vector3 outward = new Vector3(Mathf.Sign(corner.x), 0f, corner.z > 1f ? 1f : -1f);
                flag.transform.localRotation = Quaternion.LookRotation(Vector3.Cross(outward.normalized, Vector3.up), Vector3.up); // local +X = outward
            }
            SceneAssets.MarkStatic(parent);
        }

        /// <summary>0.45 × 0.35 m flag with a slight wave, in local +X (from the pole) × +Y.</summary>
        static Mesh BuildFlagMesh()
        {
            const int n = 6;
            const float w = 0.45f, h = 0.35f;
            var b = new SceneMeshBuilder();
            var white = Color.white;
            for (int i = 0; i < n; i++)
            {
                float x0 = w * i / n, x1 = w * (i + 1) / n;
                float z0 = 0.04f * Mathf.Sin(x0 * 14f), z1 = 0.04f * Mathf.Sin(x1 * 14f);
                var a = new Vector3(x0, 0f, z0);
                var bb = new Vector3(x1, 0f, z1);
                var c = new Vector3(x1, h, z1);
                var d = new Vector3(x0, h, z0);
                Vector3 normal = Vector3.Cross(c - a, bb - a).normalized;
                b.AddQuad(a, bb, c, d, normal, white,
                    new Vector2(x0 / w, 0f), new Vector2(x1 / w, 0f), new Vector2(x1 / w, 1f), new Vector2(x0 / w, 1f));
            }
            return b.ToMesh("Corner Flag");
        }
    }
}
