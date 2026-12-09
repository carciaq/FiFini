using Fifini.Core.Settings;
using Fifini.Runtime.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Fifini.EditorTools.Diagnostics
{
    /// <summary>
    /// Stage D editor menus: FiFini ▸ Benchmark ▸ High / Low (enters play mode in Main.unity, runs the scripted loop,
    /// logs the summary and the CSV path, leaves play mode) and FiFini ▸ Debug ▸ Test Inputs / Perf HUD.
    /// </summary>
    [InitializeOnLoad]
    public static class DiagnosticsMenu
    {
        const string PendingKey = "Fifini.Benchmark.Pending";       // SessionState: survives the domain reload
        const string TestInputsKey = "Fifini.Debug.TestInputs";     // EditorPrefs
        const string TestInputsMenu = "FiFini/Debug/Test Inputs (K R O, F5-F8)";
        const string PerfHudMenu = "FiFini/Debug/Perf HUD (F9)";

        static DiagnosticsMenu()
        {
            DebugToggles.TestInputs = EditorPrefs.GetBool(TestInputsKey, true);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            BenchmarkRunner.Finished += OnBenchmarkFinished;
        }

        [MenuItem("FiFini/Benchmark/Run at High", priority = 20)]
        static void RunHigh() => Run(SimQuality.High);

        [MenuItem("FiFini/Benchmark/Run at Low", priority = 21)]
        static void RunLow() => Run(SimQuality.Low);

        [MenuItem("FiFini/Benchmark/Open Results Folder", priority = 40)]
        static void OpenFolder() => EditorUtility.RevealInFinder(Application.persistentDataPath + "/");

        static void Run(SimQuality quality)
        {
            if (EditorApplication.isPlaying)
            {
                Start(quality);
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (System.IO.File.Exists(SceneBuilder.ScenePath))
                EditorSceneManager.OpenScene(SceneBuilder.ScenePath);
            SessionState.SetString(PendingKey, quality.ToString());
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode) return;
            DebugToggles.TestInputs = EditorPrefs.GetBool(TestInputsKey, true);
            string pending = SessionState.GetString(PendingKey, "");
            if (pending.Length == 0) return;
            SessionState.EraseString(PendingKey);
            Start(pending == nameof(SimQuality.Low) ? SimQuality.Low : SimQuality.High);
        }

        static void Start(SimQuality quality)
        {
            var runner = BenchmarkRunner.Instance != null ? BenchmarkRunner.Instance : Object.FindFirstObjectByType<BenchmarkRunner>();
            if (runner == null)
            {
                // Scenes built before Stage D: add one on the fly.
                runner = new GameObject("Benchmark (temporary)").AddComponent<BenchmarkRunner>();
                Debug.Log("[FiFini] Benchmark: no BenchmarkRunner in the scene (rebuild with FiFini ▸ Build Scene); added a temporary one.");
            }
            if (!runner.Begin(quality)) return;
            SessionState.SetBool(PendingKey + ".StopAfter", true);
        }

        static void OnBenchmarkFinished(string csv, string summary)
        {
            if (!SessionState.GetBool(PendingKey + ".StopAfter", false)) return;
            SessionState.EraseBool(PendingKey + ".StopAfter");
            EditorApplication.delayCall += () => EditorApplication.isPlaying = false;
        }

        [MenuItem(TestInputsMenu, priority = 60)]
        static void ToggleTestInputs()
        {
            bool on = !EditorPrefs.GetBool(TestInputsKey, true);
            EditorPrefs.SetBool(TestInputsKey, on);
            DebugToggles.TestInputs = on;
            DebugToggles.NotifyChanged();
        }

        [MenuItem(TestInputsMenu, true)]
        static bool ToggleTestInputsValidate()
        {
            Menu.SetChecked(TestInputsMenu, EditorPrefs.GetBool(TestInputsKey, true));
            return true;
        }

        [MenuItem(PerfHudMenu, priority = 61)]
        static void TogglePerfHud()
        {
            DebugToggles.PerfHud = !DebugToggles.PerfHud;
            DebugToggles.NotifyChanged();
        }

        [MenuItem(PerfHudMenu, true)]
        static bool TogglePerfHudValidate()
        {
            Menu.SetChecked(PerfHudMenu, DebugToggles.PerfHud);
            return true;
        }
    }
}
