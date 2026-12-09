using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.Diagnostics
{
    /// <summary>
    /// Debug switches shared by the runtime (Stage D).
    /// <list type="bullet">
    /// <item><see cref="TestInputs"/>: the developer test inputs (B2's <c>BallTestKick</c> K/R/O, C1's
    /// <c>PlayerTestInput</c> F5–F8). On in the editor (menu FiFini ▸ Debug ▸ Test Inputs), off in a release build
    /// unless it was started with <c>-fifiniDebug</c>.</item>
    /// <item><see cref="PerfHud"/>: per-system ms and CPU/GPU frame time in the HUD. Toggle with F9.</item>
    /// </list>
    /// </summary>
    public static class DebugToggles
    {
        public const string DebugArgument = "-fifiniDebug";

        static bool? _testInputs;

        /// <summary>Developer test inputs allowed. The editor sets it from its menu toggle.</summary>
        public static bool TestInputs
        {
            get
            {
                if (!_testInputs.HasValue) _testInputs = Application.isEditor || HasArgument(DebugArgument);
                return _testInputs.Value;
            }
            set => _testInputs = value;
        }

        /// <summary>Detailed performance lines in the HUD (F9).</summary>
        public static bool PerfHud { get; set; }

        public static event Action Changed;

        public static void NotifyChanged() => Changed?.Invoke();

        /// <summary>True if the process was started with <paramref name="argument"/> (case-insensitive).</summary>
        public static bool HasArgument(string argument)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (string.Equals(a, argument, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The value after <paramref name="argument"/> on the command line, or null.</summary>
        public static string ArgumentValue(string argument)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], argument, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        /// <summary>F9 pressed this frame (Input System, legacy fallback).</summary>
        public static bool PerfHudKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null) return kb.f9Key.wasPressedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.F9);
#else
            return false;
#endif
        }
    }
}
