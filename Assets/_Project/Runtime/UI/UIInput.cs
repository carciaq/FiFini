using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.UI
{
    /// <summary>Keyboard shortcuts of the UI (B6).</summary>
    public enum UIKey
    {
        TogglePanel,        // Tab
        ToggleHud,          // H
        Pause,              // Space
        StepFrame,          // N
        ToggleReplay,       // T
        PreviousMarker,     // ,
        NextMarker,         // .
        Slower,             // [
        Faster,             // ]
    }

    /// <summary>
    /// Shortcut keys with the Input System when its backend is enabled and the legacy Input Manager otherwise.
    /// Chosen to stay clear of the other workstreams: B2 K/R/O, B4 1–9/C/L/W/A/S/D/Q/E/Shift, B5 F1–F5.
    /// </summary>
    public static class UIInput
    {
        public static bool Pressed(UIKey key)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                switch (key)
                {
                    case UIKey.TogglePanel: return kb.tabKey.wasPressedThisFrame;
                    case UIKey.ToggleHud: return kb.hKey.wasPressedThisFrame;
                    case UIKey.Pause: return kb.spaceKey.wasPressedThisFrame;
                    case UIKey.StepFrame: return kb.nKey.wasPressedThisFrame;
                    case UIKey.ToggleReplay: return kb.tKey.wasPressedThisFrame;
                    case UIKey.PreviousMarker: return kb.commaKey.wasPressedThisFrame;
                    case UIKey.NextMarker: return kb.periodKey.wasPressedThisFrame;
                    case UIKey.Slower: return kb.leftBracketKey.wasPressedThisFrame;
                    case UIKey.Faster: return kb.rightBracketKey.wasPressedThisFrame;
                }
                return false;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            switch (key)
            {
                case UIKey.TogglePanel: return Input.GetKeyDown(KeyCode.Tab);
                case UIKey.ToggleHud: return Input.GetKeyDown(KeyCode.H);
                case UIKey.Pause: return Input.GetKeyDown(KeyCode.Space);
                case UIKey.StepFrame: return Input.GetKeyDown(KeyCode.N);
                case UIKey.ToggleReplay: return Input.GetKeyDown(KeyCode.T);
                case UIKey.PreviousMarker: return Input.GetKeyDown(KeyCode.Comma);
                case UIKey.NextMarker: return Input.GetKeyDown(KeyCode.Period);
                case UIKey.Slower: return Input.GetKeyDown(KeyCode.LeftBracket);
                case UIKey.Faster: return Input.GetKeyDown(KeyCode.RightBracket);
            }
            return false;
#else
            return false;
#endif
        }
    }
}
