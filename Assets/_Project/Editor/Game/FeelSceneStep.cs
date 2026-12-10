using Fifini.Core.Game;
using Fifini.Runtime;
using Fifini.Runtime.Cloth;
using Fifini.Runtime.Game.Feel;
using Fifini.Runtime.SetPieces;
using Fifini.Runtime.Stadium;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;

namespace Fifini.EditorTools.Game
{
    /// <summary>
    /// Game · 1120 (G3b): game feel. A "Game Feel" object under Simulation with
    /// <see cref="GameFeelHub"/> (wired to the ball, the set-piece director and the goal net), <see cref="GameAudio"/>
    /// (clips from <c>Assets/_Project/Art/Audio/&lt;name&gt;.wav|ogg</c> when present), <see cref="GoalMoment"/> (slow motion +
    /// flash volume, created at runtime), <see cref="GameCameraShake"/> with two Cinemachine impulse sources, and a
    /// "Ball Trail" child (<see cref="TrailRenderer"/> + <see cref="BallTrail"/>, material
    /// <c>Rendering/Game/BallTrail.mat</c> on <c>Fifini/BallTrail</c>). Adds a <see cref="CinemachineImpulseListener"/> to
    /// the rig's CM cameras (B4 · 150).
    /// </summary>
    public sealed class FeelSceneStep : ISceneBuildStep
    {
        public const string AudioFolder = "Assets/_Project/Art/Audio";
        public const string TrailMaterialPath = "Assets/_Project/Rendering/Game/BallTrail.mat";

        public int Order => 1120;
        public string Name => "Game feel (trail, goal moment, shake, audio)";

        public void Build(SceneBuildContext ctx)
        {
            var go = ctx.Create("Game Feel", ctx.Simulation);

            // ---- Hub
            BallComponent ball = null;
            var ballGo = ctx.Get(SceneKeys.Ball);
            if (ballGo != null) ball = ballGo.GetComponent<BallComponent>();
            if (ball == null) ball = Object.FindFirstObjectByType<BallComponent>();

            GoalNetCloth net = null;
            var netGo = ctx.Get(SceneKeys.GoalNet);
            if (netGo != null) net = netGo.GetComponentInChildren<GoalNetCloth>(true);
            if (net == null) net = Object.FindFirstObjectByType<GoalNetCloth>();

            var hub = go.AddComponent<GameFeelHub>();
            hub.Ball = ball;
            hub.SetPieces = Object.FindFirstObjectByType<SetPieceDirector>();
            hub.Net = net;
            if (ball == null) Debug.LogWarning("[FiFini] Game feel: no ball in the scene; the hub looks for one at runtime.");

            // ---- Audio
            var audio = go.AddComponent<GameAudio>();
            audio.Hub = hub;
            int found = 0;
            foreach (var sound in GameFeelSynth.All)
            {
                var clip = LoadClip(GameFeelSynth.FileName(sound));
                audio.SetClip(sound, clip);
                if (clip != null) found++;
            }
            Debug.Log($"[FiFini] Game feel: {found}/{GameFeelSynth.All.Length} sounds found in {AudioFolder}; " +
                      "the others use synthesised placeholders.");

            // ---- Goal moment (slow motion + flash volume, created at runtime)
            var moment = go.AddComponent<GoalMoment>();
            moment.Hub = hub;

            // ---- Camera shake
            var shake = go.AddComponent<GameCameraShake>();
            shake.Hub = hub;
            shake.FrameImpulse = CreateImpulse(go.transform, "Impulse Frame", 0.35f, CinemachineImpulseDefinition.ImpulseShapes.Explosion);
            shake.KickImpulse = CreateImpulse(go.transform, "Impulse Kick", 0.15f, CinemachineImpulseDefinition.ImpulseShapes.Recoil);
            var rig = Object.FindFirstObjectByType<CameraRig>();
            int listeners = GameCameraShake.EnsureListeners(rig);
            if (listeners == 0) listeners = AddListenersByName(ctx.Cameras);
            if (listeners == 0) Debug.LogWarning("[FiFini] Game feel: no CM cameras found; camera shake listeners are added at runtime.");

            // ---- Ball trail
            var trailGo = new GameObject("Ball Trail");
            trailGo.transform.SetParent(go.transform, false);
            if (ball != null) trailGo.transform.position = ball.transform.position;
            var trailRenderer = trailGo.AddComponent<TrailRenderer>();
            var trail = trailGo.AddComponent<BallTrail>();
            trail.Hub = hub;
            trail.Configure(trailRenderer, 0.22f);
            trailRenderer.emitting = false;
            var material = LoadOrCreateTrailMaterial();
            if (material != null) trailRenderer.sharedMaterial = material;
        }

        static AudioClip LoadClip(string fileName)
        {
            string[] extensions = { ".wav", ".ogg" };
            foreach (var ext in extensions)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioFolder + "/" + fileName + ext);
                if (clip != null) return clip;
            }
            return null;
        }

        static CinemachineImpulseSource CreateImpulse(Transform parent, string objectName, float duration,
                                                      CinemachineImpulseDefinition.ImpulseShapes shape)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(parent, false);
            var source = go.AddComponent<CinemachineImpulseSource>();
            GameCameraShake.ConfigureSource(source, duration, shape);
            return source;
        }

        /// <summary>Fallback when there is no <see cref="CameraRig"/>: CM cameras named "CM &lt;name&gt;" under the cameras root.</summary>
        static int AddListenersByName(Transform camerasRoot)
        {
            if (camerasRoot == null) return 0;
            int count = 0;
            foreach (var cam in camerasRoot.GetComponentsInChildren<CinemachineCamera>(true))
            {
                if (cam == null || !cam.name.StartsWith("CM ")) continue;
                GameCameraShake.EnsureListener(cam);
                count++;
            }
            return count;
        }

        static Material LoadOrCreateTrailMaterial()
        {
            var shader = Shader.Find(BallTrail.ShaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[FiFini] Game feel: shader '{BallTrail.ShaderName}' not found; the trail creates a runtime material.");
                return null;
            }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(TrailMaterialPath);
            if (mat != null)
            {
                if (mat.shader != shader)
                {
                    mat.shader = shader;
                    EditorUtility.SetDirty(mat);
                }
                return mat;
            }
            EnsureFolder("Assets/_Project/Rendering/Game");
            mat = new Material(shader) { name = "BallTrail" };
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Intensity", 1.2f);
            AssetDatabase.CreateAsset(mat, TrailMaterialPath);
            return mat;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
