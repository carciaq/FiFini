using Fifini.Core.Cloth;
using Fifini.Core.SetPieces;
using Fifini.Runtime;
using Fifini.Runtime.Cloth;
using UnityEngine;

namespace Fifini.EditorTools.Cloth
{
    /// <summary>
    /// Corner flag at <see cref="PitchGeometry.CornerPositiveX"/>: a white pole (1.5 m) and a nylon flag pinned along
    /// its top, simulated by <see cref="CornerFlagCloth"/> and drawn by <see cref="ClothMeshRenderer"/>.
    /// </summary>
    public sealed class CornerFlagSceneStep : ISceneBuildStep
    {
        public int Order => 210;
        public string Name => "Cloth: corner flag";

        public const float PoleRadius = 0.02f;
        public const float FlagWidth = 0.5f;
        public const float FlagHeight = 0.4f;

        public void Build(SceneBuildContext ctx)
        {
            var root = ctx.Create("CornerFlag", ctx.Props);
            root.transform.position = PitchGeometry.CornerPositiveX.ToUnity();
            ctx.Register(SceneKeys.CornerFlag, root);

            // Pole: Unity's cylinder primitive is 2 m tall and 1 m wide, centred on its pivot.
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "Pole";
            pole.transform.SetParent(root.transform, false);
            pole.transform.localPosition = new Vector3(0f, PitchGeometry.CornerFlagHeight * 0.5f, 0f);
            pole.transform.localScale = new Vector3(PoleRadius * 2f, PitchGeometry.CornerFlagHeight * 0.5f, PoleRadius * 2f);
            Object.DestroyImmediate(pole.GetComponent<Collider>()); // the cloth uses its own capsule collider
            pole.GetComponent<MeshRenderer>().sharedMaterial = ClothMaterials.PoleMaterial();

            var flag = ctx.Create("Flag", root.transform);
            flag.AddComponent<MeshFilter>();
            var mr = flag.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ClothMaterials.FlagMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            var cloth = flag.AddComponent<CornerFlagCloth>();
            cloth.Setup(ClothPresetSlot.Flag, "corner-flag");
            // Toward the inside of the pitch (−X, +Z) at rest; the wind takes over from there.
            cloth.Configure(PitchGeometry.CornerFlagHeight, PoleRadius, FlagWidth, FlagHeight, 12, 10,
                            new Vector3(-1f, 0f, 1f));
            var renderer = flag.AddComponent<ClothMeshRenderer>();
            renderer.Source = cloth;
            renderer.UvPerMetre = new Vector2(1f / FlagWidth, 1f / FlagHeight);
            flag.AddComponent<ClothDebugOverlay>().Source = cloth;
        }
    }

    /// <summary>
    /// Goal net pinned to the frame perimeter, ground pegs and rear support bar, with regulation dimensions from
    /// <see cref="PitchGeometry"/>. The frame itself is B4's (<see cref="SceneKeys.GoalFrame"/>); the net is built from
    /// the geometry constants so it does not depend on B4's objects. Ball coupling happens at runtime
    /// (<see cref="GoalNetCloth"/> finds the ball component), because the ball step (300–399) runs after this one.
    /// </summary>
    public sealed class GoalNetSceneStep : ISceneBuildStep
    {
        public int Order => 220;
        public string Name => "Cloth: goal net";

        public void Build(SceneBuildContext ctx)
        {
            var net = ctx.Create("GoalNet", ctx.Goal);
            net.transform.position = Vector3.zero; // centre of the goal line
            ctx.Register(SceneKeys.GoalNet, net);

            net.AddComponent<MeshFilter>();
            var mr = net.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ClothMaterials.NetMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            var cloth = net.AddComponent<GoalNetCloth>();
            cloth.Setup(ClothPresetSlot.Net, "goal-net");
            cloth.Configure(new GoalNetSpec());
            if (ctx.TryGet(SceneKeys.Ball, out var ball)) cloth.BallObject = ball;

            var renderer = net.AddComponent<ClothMeshRenderer>();
            renderer.Source = cloth;
            renderer.UvPerMetre = Vector2.one / ClothMaterials.NetHoleSize;
            net.AddComponent<ClothDebugOverlay>().Source = cloth;
        }
    }
}
