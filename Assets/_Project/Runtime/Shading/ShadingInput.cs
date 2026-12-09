using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.Shading
{
    /// <summary>
    /// Function-key shortcuts for the shading components (F1–F4 modes, F5 wireframe), with the Input System when its
    /// backend is enabled and the legacy Input Manager otherwise. Function keys stay clear of the letter and digit
    /// shortcuts of the other workstreams.
    /// </summary>
    public static class ShadingInput
    {
        /// <summary>F1..F12 pressed this frame.</summary>
        public static bool FunctionKeyPressed(int number)
        {
            if (number < 1 || number > 12) return false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null) return kb[Key.F1 + (number - 1)].wasPressedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.F1 + (number - 1));
#else
            return false;
#endif
        }
    }
}
