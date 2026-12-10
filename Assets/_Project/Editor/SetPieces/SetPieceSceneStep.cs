using Fifini.Core.SetPieces;
using Fifini.Runtime;
using Fifini.Runtime.SetPieces;
using UnityEngine;

namespace Fifini.EditorTools.SetPieces
{
    /// <summary>
    /// C2 · 800: the <see cref="SetPieceDirector"/> (under Simulation; the game's shot engine, driven by the
    /// <c>GameDirector</c> added by the Game · 1100 step) and capsule placeholders for the kicker, the
    /// goalkeeper and the free-kick wall (under Characters). The placeholders are registered as
    /// <see cref="SceneKeys.Kicker"/> / <see cref="SceneKeys.Goalkeeper"/> only if nothing (C1) registered those keys
    /// first; at runtime the director prefers any other <see cref="ISetPieceKicker"/> / <see cref="ISetPieceKeeper"/>
    /// with a higher priority, and the placeholders then hide themselves.
    /// </summary>
    public sealed class SetPieceSceneStep : ISceneBuildStep
    {
        public int Order => 800;
        public string Name => "C2 Set pieces (director, placeholder kicker / keeper / wall)";

        static readonly Color KickerColor = new Color(0.82f, 0.18f, 0.2f);
        static readonly Color KeeperColor = new Color(0.95f, 0.8f, 0.15f);
        static readonly Color WallColor = new Color(0.2f, 0.35f, 0.85f);

        public void Build(SceneBuildContext ctx)
        {
            var directorGo = ctx.Create("Set Pieces", ctx.Simulation);
            var director = directorGo.AddComponent<SetPieceDirector>();
            var ballGo = ctx.Get(SceneKeys.Ball);
            if (ballGo != null) director.Ball = ballGo.GetComponent<BallComponent>();
            else Debug.LogWarning("[FiFini] C2: no ball registered; the set-piece director will look for one at runtime.");

            Transform parent = ctx.Characters != null ? ctx.Characters : ctx.Simulation;

            if (ctx.Get(SceneKeys.Kicker) == null)
            {
                // Named "Kicker" so systems that look the kicker up by name (focus modes) find it.
                var kicker = CreateMannequin<MannequinKicker>("Kicker", parent, KickerColor,
                                                              PitchGeometry.PenaltySpot.ToUnity() + new Vector3(-1f, 0f, 2.6f));
                ctx.Register(SceneKeys.Kicker, kicker.gameObject);
            }
            else
            {
                Debug.Log("[FiFini] C2: a kicker is already registered; no placeholder kicker created.");
            }

            if (ctx.Get(SceneKeys.Goalkeeper) == null)
            {
                var keeper = CreateMannequin<MannequinKeeper>("Goalkeeper", parent, KeeperColor, new Vector3(0f, 0f, 0.3f));
                keeper.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
                ctx.Register(SceneKeys.Goalkeeper, keeper.gameObject);
            }
            else
            {
                Debug.Log("[FiFini] C2: a goalkeeper is already registered; no placeholder keeper created.");
            }

            // The wall's capsules are created at runtime (one per player, up to FreeKickWall.MaxPlayers).
            var wallGo = ctx.Create("Free-kick wall (placeholder)", parent);
            var wall = wallGo.AddComponent<MannequinWall>();
            wall.BodyMaterial = MannequinBase.CreateMaterial(WallColor);
        }

        static T CreateMannequin<T>(string name, Transform parent, Color color, Vector3 position) where T : MannequinBase
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(go.transform, false);

            var material = MannequinBase.CreateMaterial(color);
            var m = go.AddComponent<T>();
            m.BodyMaterial = material;
            m.BodyColor = color;
            MannequinBase.ConfigureBody(body.transform, material, color, m.Height, 0.25f);
            return m;
        }
    }
}
