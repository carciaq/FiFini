using System.Text;
using Fifini.Core.Player;
using Fifini.Core.SetPieces;
using Fifini.Runtime;
using Fifini.Runtime.Player;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Fifini.EditorTools
{
    /// <summary>
    /// C1 scene content: the kicker at the set-piece position (start of the planned penalty run-up) and the goalkeeper
    /// on the goal line, both built from Player.fbx with their kit, registered as <see cref="SceneKeys.Kicker"/> and
    /// <see cref="SceneKeys.Goalkeeper"/>. Each character gets: <see cref="PlayerCharacter"/> (Animator stepped by the
    /// simulation clock), <see cref="PlayerFootIk"/>, <see cref="BodyCapsules"/>, the shirt (our cloth + renderer, the
    /// skinned shirt with the Unity Cloth comparison, <see cref="PlayerShirt"/> switch), and
    /// <see cref="KickSequence"/> or <see cref="GoalkeeperController"/>. A temporary <see cref="PlayerTestInput"/>
    /// (F5 penalty, F6 free kick, F7 pass, F8 shirt mode) drives them until C2's director does.
    /// </summary>
    public sealed class PlayerSceneStep : ISceneBuildStep
    {
        public int Order => 700;
        public string Name => "Player (kicker + goalkeeper, kit, shirt cloth)";

        public void Build(SceneBuildContext ctx)
        {
            var log = new StringBuilder();
            var assets = PlayerAssets.Ensure(false, log);
            if (log.Length > 0) Debug.Log("[FiFini] Player assets:\n" + log);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPaths.Model);
            if (model == null || !assets.Valid)
            {
                Debug.LogWarning("[FiFini] Player assets are incomplete (see the log above); no characters added. " +
                                 "Run FiFini ▸ Player ▸ Build Player Assets, then Build Scene again.");
                return;
            }

            var ballGo = ctx.Get(SceneKeys.Ball);
            var ball = ballGo != null ? ballGo.GetComponent<BallComponent>() : null;

            // Kicker: at the start of a penalty run-up toward the configured target.
            var config = new SetPieceConfig();
            var kicker = CreatePlayer(ctx, model, assets, "Kicker", assets.KickerKit, false);
            var sequence = kicker.AddComponent<KickSequence>();
            sequence.Character = kicker.GetComponent<PlayerCharacter>();
            sequence.Ball = ball;
            sequence.Profiles = assets.Profiles;
            var ballPos = PitchGeometry.PenaltySpot + new System.Numerics.Vector3(0f, 0.11f, 0f);
            var target = PitchGeometry.GoalMouthPoint(config.GoalTarget.X, config.GoalTarget.Y);
            var plan = KickApproachPlanner.Plan(ballPos, target, 0f, assets.Profiles.penalty.ToCore(),
                                                new KickApproachSettings { RunUpDistance = 2.5f });
            kicker.transform.SetPositionAndRotation(plan.ApproachStart.ToUnity(),
                                                    Quaternion.Euler(0f, plan.ApproachStartYaw * Mathf.Rad2Deg, 0f));
            ctx.Register(SceneKeys.Kicker, kicker);

            // Goalkeeper: on the goal line, facing the pitch.
            var keeper = CreatePlayer(ctx, model, assets, "Goalkeeper", assets.KeeperKit, true);
            var gk = keeper.AddComponent<GoalkeeperController>();
            gk.Character = keeper.GetComponent<PlayerCharacter>();
            gk.Profiles = assets.Profiles;
            keeper.transform.SetPositionAndRotation(new Vector3(0f, 0f, 0.3f), Quaternion.LookRotation(Vector3.forward));
            ctx.Register(SceneKeys.Goalkeeper, keeper);

            if (ball != null)
            {
                var input = ctx.Create("Player test input (F5 penalty, F6 free kick, F7 pass, F8 shirt)", ctx.Characters);
                input.AddComponent<PlayerTestInput>().Configure(sequence, gk, ball);
            }
            else
            {
                Debug.LogWarning("[FiFini] No ball registered (SceneKeys.Ball); the kicker has nothing to kick.");
            }
        }

        static GameObject CreatePlayer(SceneBuildContext ctx, GameObject model, PlayerAssets.Bundle assets, string name,
                                       PlayerKitMaterials.KitMaterials kit, bool keeper)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, ctx.Characters);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = name;

            var animator = go.GetComponent<Animator>();
            if (animator == null) animator = go.AddComponent<Animator>();
            animator.runtimeAnimatorController = assets.Controller;
            animator.applyRootMotion = true;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            // Body: kit regions as submeshes; the joint rings mesh is hidden.
            var body = PlayerKitBuilder.FindBody(go);
            body.sharedMesh = assets.BodyKit;
            body.sharedMaterials = kit.Body;
            body.shadowCastingMode = ShadowCastingMode.On;
            body.updateWhenOffscreen = true;
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr != body) smr.gameObject.SetActive(false);

            // Collision capsules for the shirt.
            var capsules = go.AddComponent<BodyCapsules>();
            capsules.SetDefinitions(animator, assets.Body.capsules);

            // Skinned shirt (source of the cloth targets; also the Unity Cloth comparison and the "skinned" mode).
            var skinnedGo = new GameObject("Shirt (skinned / Unity Cloth)");
            skinnedGo.transform.SetParent(body.transform.parent, false);
            skinnedGo.transform.localPosition = body.transform.localPosition;
            skinnedGo.transform.localRotation = body.transform.localRotation;
            skinnedGo.transform.localScale = body.transform.localScale;
            var skinned = skinnedGo.AddComponent<SkinnedMeshRenderer>();
            skinned.sharedMesh = assets.Shirt;
            skinned.bones = body.bones;
            skinned.rootBone = body.rootBone;
            skinned.sharedMaterial = kit.Shirt;
            skinned.updateWhenOffscreen = true;
            skinned.shadowCastingMode = ShadowCastingMode.On;
            var unityCloth = skinnedGo.AddComponent<UnityClothShirt>();
            unityCloth.Configure(capsules);

            // Character driver + foot IK.
            var ik = go.AddComponent<PlayerFootIk>();
            var character = go.AddComponent<PlayerCharacter>();
            string id = keeper ? "keeper" : "kicker";
            character.Configure(ik, id);

            // Our cloth shirt.
            var clothGo = new GameObject("Shirt (FiFini cloth)");
            clothGo.transform.SetParent(go.transform, false);
            clothGo.AddComponent<MeshFilter>();
            var clothRenderer = clothGo.AddComponent<MeshRenderer>();
            clothRenderer.sharedMaterial = kit.Shirt;
            clothRenderer.shadowCastingMode = ShadowCastingMode.On;
            var cloth = clothGo.AddComponent<PlayerShirtCloth>();
            cloth.Configure(character, skinned, capsules, id + "-shirt");
            clothGo.AddComponent<PlayerShirtRenderer>().Source = cloth;

            var shirt = go.AddComponent<PlayerShirt>();
            shirt.Configure(cloth, skinned, unityCloth, ShirtSimulation.FifiniCloth);
            return go;
        }
    }
}
