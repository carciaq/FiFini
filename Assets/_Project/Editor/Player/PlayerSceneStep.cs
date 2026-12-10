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
    /// simulation clock), <see cref="PlayerFootIk"/>, the shirt (a plain skinned mesh with the Fifini/Shirt ripple
    /// shader, <see cref="PlayerShirt"/> feeds it the player's speed; no cloth simulation), and
    /// <see cref="KickSequence"/> (C2's <c>ISetPieceKicker</c>) or <see cref="GoalkeeperController"/> (<c>ISetPieceKeeper</c>).
    /// A <see cref="PlayerWall"/> of six defender copies is C2's wall visual. Registering the Kicker / Goalkeeper keys
    /// before C2's step (800) makes it skip its mannequins; at runtime the director picks these actors (priority 10)
    /// and hides the placeholder wall. <see cref="PlayerTestInput"/> (F5–F8) is added disabled, for testing without
    /// the director.
    /// </summary>
    public sealed class PlayerSceneStep : ISceneBuildStep
    {
        public int Order => 700;
        public string Name => "Player (kicker + goalkeeper, kit, skinned shirt)";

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

            // Free-kick wall visual: six defender copies (skinned shirt), hidden until the director shows them.
            var wallRoot = ctx.Create("Wall (players)", ctx.Characters);
            var members = new System.Collections.Generic.List<PlayerCharacter>();
            for (int i = 0; i < 6; i++)
            {
                var member = CreateWallMember(ctx, model, assets, wallRoot.transform, i);
                if (member != null) members.Add(member);
            }
            wallRoot.AddComponent<PlayerWall>().Configure(members);

            if (ball != null)
            {
                // Test keys for playing without the set-piece director; disabled by default (the director drives the players).
                var input = ctx.Create("Player test input (enable for F5 penalty, F6 free kick, F7 pass, F8 shirt)", ctx.Characters);
                var test = input.AddComponent<PlayerTestInput>();
                test.Configure(sequence, gk, ball);
                test.enabled = false;
            }
            else
            {
                Debug.LogWarning("[FiFini] No ball registered (SceneKeys.Ball); the kicker has nothing to kick.");
            }
        }

        static PlayerCharacter CreateWallMember(SceneBuildContext ctx, GameObject model, PlayerAssets.Bundle assets,
                                                Transform parent, int index)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = $"Wall player {index + 1}";
            var animator = go.GetComponent<Animator>();
            if (animator == null) animator = go.AddComponent<Animator>();
            animator.runtimeAnimatorController = assets.Controller;
            animator.applyRootMotion = true;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            var kit = assets.DefenderKit;
            var body = PlayerKitBuilder.FindBody(go);
            body.sharedMesh = assets.BodyKit;
            body.sharedMaterials = kit.Body;
            body.updateWhenOffscreen = true;
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr != body) smr.gameObject.SetActive(false);

            var shirt = CreateShirt(body, assets, kit);
            go.AddComponent<PlayerShirt>().Configure(shirt);

            var character = go.AddComponent<PlayerCharacter>();
            character.Configure(null, $"wall-{index}");
            return character;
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

            // Skinned shirt following the bones; the Fifini/Shirt shader adds the wind/speed ripple.
            var shirt = CreateShirt(body, assets, kit);
            shirt.shadowCastingMode = ShadowCastingMode.On;
            go.AddComponent<PlayerShirt>().Configure(shirt);

            // Character driver + foot IK.
            var ik = go.AddComponent<PlayerFootIk>();
            var character = go.AddComponent<PlayerCharacter>();
            string id = keeper ? "keeper" : "kicker";
            character.Configure(ik, id);
            return go;
        }

        /// <summary>The shirt as a skinned mesh on the body's bones (same transform as the body renderer).</summary>
        static SkinnedMeshRenderer CreateShirt(SkinnedMeshRenderer body, PlayerAssets.Bundle assets,
                                               PlayerKitMaterials.KitMaterials kit)
        {
            var shirtGo = new GameObject("Shirt (skinned)");
            shirtGo.transform.SetParent(body.transform.parent, false);
            shirtGo.transform.localPosition = body.transform.localPosition;
            shirtGo.transform.localRotation = body.transform.localRotation;
            shirtGo.transform.localScale = body.transform.localScale;
            var shirt = shirtGo.AddComponent<SkinnedMeshRenderer>();
            shirt.sharedMesh = assets.Shirt;
            shirt.bones = body.bones;
            shirt.rootBone = body.rootBone;
            shirt.sharedMaterial = kit.Shirt;
            shirt.updateWhenOffscreen = true;
            return shirt;
        }
    }
}
