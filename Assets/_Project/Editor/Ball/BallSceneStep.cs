using Fifini.Core.Ball;
using Fifini.Core.SetPieces;
using Fifini.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools
{
    /// <summary>
    /// B2 scene content: the ball on the penalty spot (registered as <see cref="SceneKeys.Ball"/>) with its
    /// <see cref="BallComponent"/> (simulator, goal-frame obstacles, overlays) and the temporary
    /// <see cref="BallTestKick"/> (K = solve + kick at a random goal-mouth target, R = reset, O = overlays).
    /// If no goal frame visual has been registered yet (B4 owns it), a plain placeholder frame is added so the
    /// collisions can be seen; it is not registered under <see cref="SceneKeys.GoalFrame"/>.
    /// </summary>
    public sealed class BallSceneStep : ISceneBuildStep
    {
        public int Order => 300;
        public string Name => "Ball (simulator, goal-frame obstacles, test kick)";

        public void Build(SceneBuildContext ctx)
        {
            var mesh = BallAssets.EnsureMesh(false);
            var materials = BallAssets.EnsureMaterials();
            var p = new BallParams();

            var go = ctx.Create("Ball", ctx.Simulation);
            Vector3 start = PitchGeometry.PenaltySpot.ToUnity() + Vector3.up * p.Radius;
            go.transform.position = start;
            go.transform.localScale = Vector3.one * p.Radius;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;

            var ball = go.AddComponent<BallComponent>();
            ball.StartPosition = start;
            ball.AddGoalFrame = true;
            var kick = go.AddComponent<BallTestKick>();
            kick.Ball = ball;
            ctx.Register(SceneKeys.Ball, go);

            if (ctx.Get(SceneKeys.GoalFrame) == null) BuildPlaceholderFrame(ctx);
        }

        /// <summary>White cylinders matching <see cref="GoalFrame"/>; replaced by B4's goal frame visual.</summary>
        static void BuildPlaceholderFrame(SceneBuildContext ctx)
        {
            var frame = GoalFrame.Create();
            var root = ctx.Create("Goal frame (B2 placeholder)", ctx.Goal);
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { name = "GoalFramePlaceholder" };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.95f, 0.95f, 0.95f));
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.7f);
            foreach (var cap in new[] { frame.LeftPost, frame.RightPost, frame.Crossbar })
            {
                Vector3 a = cap.A.ToUnity(), b = cap.B.ToUnity();
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.DestroyImmediate(bar.GetComponent<Collider>());
                bar.name = cap == frame.Crossbar ? "Crossbar" : (a.x < 0 ? "Left post" : "Right post");
                bar.transform.SetParent(root.transform, false);
                // Unity's cylinder is 2 m tall (Y) with radius 0.5. Extend the bar past both ends and the posts past
                // their tops by the radius so the corners are closed.
                Vector3 dir = (b - a).normalized;
                if (cap == frame.Crossbar) a -= dir * cap.Radius;
                b += dir * cap.Radius;
                float length = (b - a).magnitude;
                bar.transform.position = (a + b) * 0.5f;
                bar.transform.rotation = Quaternion.FromToRotation(Vector3.up, dir);
                bar.transform.localScale = new Vector3(2f * cap.Radius, length * 0.5f, 2f * cap.Radius);
                bar.GetComponent<MeshRenderer>().sharedMaterial = mat;
            }
        }
    }
}
