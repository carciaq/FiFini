using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fifini.EditorTools
{
    /// <summary>
    /// Generates Assets/_Project/Scenes/Main.unity from code: menu FiFini ▸ Build Scene.
    /// Re-running it rebuilds the scene from scratch (hand edits to Main.unity are lost by design:
    /// put every scene change into an <see cref="ISceneBuildStep"/>).
    /// </summary>
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/_Project/Scenes/Main.unity";

        [MenuItem("FiFini/Build Scene", priority = 0)]
        public static void BuildFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build();
        }

        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var ctx = new SceneBuildContext();
            ctx.Simulation = ctx.Create("Simulation", null).transform;
            ctx.Environment = ctx.Create("Environment", null).transform;
            ctx.Lighting = ctx.Create("Lighting", ctx.Environment).transform;
            ctx.Pitch = ctx.Create("Pitch", ctx.Environment).transform;
            ctx.Goal = ctx.Create("Goal", ctx.Environment).transform;
            ctx.Props = ctx.Create("Props", ctx.Environment).transform;
            ctx.Characters = ctx.Create("Characters", null).transform;
            ctx.Cameras = ctx.Create("Cameras", null).transform;
            ctx.UI = ctx.Create("UI", null).transform;

            var steps = TypeCache.GetTypesDerivedFrom<ISceneBuildStep>()
                .Where(t => !t.IsAbstract && !t.IsInterface && t.GetConstructor(Type.EmptyTypes) != null)
                .Select(t => (ISceneBuildStep)Activator.CreateInstance(t))
                .OrderBy(s => s.Order).ThenBy(s => s.Name)
                .ToList();

            var failed = new List<string>();
            foreach (var step in steps)
            {
                try
                {
                    step.Build(ctx);
                    Debug.Log($"[FiFini] Scene step {step.Order:D3} {step.Name}: ok");
                }
                catch (Exception e)
                {
                    failed.Add(step.Name);
                    Debug.LogError($"[FiFini] Scene step {step.Order:D3} {step.Name} failed: {e}");
                }
            }

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);
            Debug.Log(failed.Count == 0
                ? $"[FiFini] Scene built with {steps.Count} steps → {ScenePath}"
                : $"[FiFini] Scene built with errors in: {string.Join(", ", failed)}");

            // In batch mode (CI, -executeMethod) a failed step must fail the run, not just log.
            if (failed.Count > 0 && Application.isBatchMode)
                EditorApplication.Exit(1);
        }

        static void AddToBuildSettings(string path)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == path)) return;
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
