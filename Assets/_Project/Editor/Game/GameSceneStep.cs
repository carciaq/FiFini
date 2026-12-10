using Fifini.Runtime;
using Fifini.Runtime.Game;
using Fifini.Runtime.SetPieces;
using UnityEngine;

namespace Fifini.EditorTools.Game
{
    /// <summary>
    /// Game · 1100: the <see cref="GameDirector"/> and the <see cref="SwipeShotInput"/> (one "Game" object under
    /// Simulation), wired to the ball, the set-piece director (C2 · 800) and the main camera (the Cinemachine brain of
    /// G2d's rig, which the swipe must use to map screen motion onto the pitch). The set-piece director is switched to
    /// the game flow (no auto reset). The old keyboard flow (<c>SetPieceInput</c>) no longer exists.
    /// </summary>
    public sealed class GameSceneStep : ISceneBuildStep
    {
        public int Order => 1100;
        public string Name => "Game (director, swipe input)";

        public void Build(SceneBuildContext ctx)
        {
            var go = ctx.Create("Game", ctx.Simulation);

            BallComponent ball = null;
            var ballGo = ctx.Get(SceneKeys.Ball);
            if (ballGo != null) ball = ballGo.GetComponent<BallComponent>();
            if (ball == null) ball = Object.FindFirstObjectByType<BallComponent>();
            if (ball == null) Debug.LogWarning("[FiFini] Game: no ball in the scene; the game director will look for one at runtime.");

            Camera camera = null;
            var camGo = ctx.Get(SceneKeys.MainCamera);
            if (camGo != null) camera = camGo.GetComponent<Camera>();
            if (camera == null) camera = Camera.main;

            var setPieces = Object.FindFirstObjectByType<SetPieceDirector>();
            if (setPieces != null) setPieces.AutoReset = false;
            else Debug.LogWarning("[FiFini] Game: no SetPieceDirector in the scene (C2 · 800 step); shots cannot be played.");

            var swipe = go.AddComponent<SwipeShotInput>();
            if (ball != null) swipe.Ball = ball.transform;
            if (camera != null) swipe.AimCamera = camera;

            var director = go.AddComponent<GameDirector>();
            director.Ball = ball;
            director.SetPieces = setPieces;
            director.SwipeInput = swipe;
        }
    }
}
