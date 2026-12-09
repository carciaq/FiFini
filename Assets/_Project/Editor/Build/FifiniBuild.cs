using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Fifini.EditorTools.Release
{
    /// <summary>
    /// Player builds (Stage D, PLAN step 56). FiFini ▸ Build ▸ Windows / Linux / macOS, or from a shell:
    /// <code>Unity -batchmode -quit -projectPath . -executeMethod Fifini.EditorTools.Release.FifiniBuild.BuildFromCommandLine -fifiniTarget Windows</code>
    /// Each build regenerates Main.unity (FiFini ▸ Build Scene), puts it alone in the scene list, sets the product
    /// name "FiFini" and <see cref="Version"/>, turns on Frame Timing Stats, and writes to Builds/&lt;platform&gt;/.
    ///
    /// Unity Hub modules needed (Installs ▸ ⚙ ▸ Add modules): building for the editor's own OS needs nothing extra
    /// with the IL2CPP-free default (Mono); "Windows Build Support (Mono)" from macOS/Linux, "Linux Build Support
    /// (Mono)" from Windows/macOS, "Mac Build Support (Mono)" from Windows/Linux.
    /// </summary>
    public static class FifiniBuild
    {
        public const string ProductName = "FiFini";
        public const string Version = "0.10.0";
        public const string TargetArgument = "-fifiniTarget";
        const string OutputRoot = "Builds";

        public enum Platform { Windows, Linux, MacOS }

        [MenuItem("FiFini/Build/Windows", priority = 60)]
        static void BuildWindows() => BuildFromMenu(Platform.Windows);

        [MenuItem("FiFini/Build/Linux", priority = 61)]
        static void BuildLinux() => BuildFromMenu(Platform.Linux);

        [MenuItem("FiFini/Build/macOS", priority = 62)]
        static void BuildMac() => BuildFromMenu(Platform.MacOS);

        static void BuildFromMenu(Platform platform)
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var report = Build(platform);
            if (report != null && report.summary.result == BuildResult.Succeeded)
                EditorUtility.RevealInFinder(report.summary.outputPath);
        }

        /// <summary>For <c>-executeMethod</c>. Reads <c>-fifiniTarget Windows|Linux|MacOS</c> (default: the editor's OS).
        /// Exits with code 1 if the build fails.</summary>
        public static void BuildFromCommandLine()
        {
            var platform = EditorOS();
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], TargetArgument, StringComparison.OrdinalIgnoreCase) &&
                    Enum.TryParse(args[i + 1], true, out Platform p))
                    platform = p;
            var report = Build(platform);
            bool ok = report != null && report.summary.result == BuildResult.Succeeded;
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>Builds <paramref name="platform"/>. Returns null if the target's module is not installed.</summary>
        public static BuildReport Build(Platform platform)
        {
            var (target, group, exe) = Describe(platform);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                Debug.LogError($"[FiFini] Build: {platform} support is not installed. Unity Hub ▸ Installs ▸ ⚙ ▸ Add modules ▸ " +
                               $"\"{ModuleName(platform)}\".");
                return null;
            }

            SceneBuilder.Build();   // the scene is generated, never hand-edited

            PlayerSettings.productName = ProductName;
            PlayerSettings.bundleVersion = Version;
            PlayerSettings.enableFrameTimingStats = true;
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(SceneBuilder.ScenePath, true) };

            string folder = Path.Combine(OutputRoot, platform.ToString());
            Directory.CreateDirectory(folder);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { SceneBuilder.ScenePath },
                locationPathName = Path.Combine(folder, exe),
                target = target,
                targetGroup = group,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            if (s.result == BuildResult.Succeeded)
                Debug.Log($"[FiFini] Build {platform} {Version}: {s.outputPath} ({s.totalSize / (1024 * 1024)} MB, {s.totalTime.TotalSeconds:F0} s).");
            else
                Debug.LogError($"[FiFini] Build {platform} failed: {s.result}, {s.totalErrors} error(s). See the Console.");
            return report;
        }

        static (BuildTarget target, BuildTargetGroup group, string exe) Describe(Platform platform)
        {
            switch (platform)
            {
                case Platform.Linux: return (BuildTarget.StandaloneLinux64, BuildTargetGroup.Standalone, "FiFini.x86_64");
                case Platform.MacOS: return (BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "FiFini.app");
                default: return (BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "FiFini.exe");
            }
        }

        static string ModuleName(Platform platform)
        {
            switch (platform)
            {
                case Platform.Linux: return "Linux Build Support (Mono)";
                case Platform.MacOS: return "Mac Build Support (Mono)";
                default: return "Windows Build Support (Mono)";
            }
        }

        static Platform EditorOS()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.OSXEditor: return Platform.MacOS;
                case RuntimePlatform.LinuxEditor: return Platform.Linux;
                default: return Platform.Windows;
            }
        }
    }
}
