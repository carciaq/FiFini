using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.Stadium
{
    /// <summary>
    /// Tiny input shim for the scene components (camera switching, orbit camera, lighting preset).
    /// Uses the Input System when its backend is enabled and the legacy Input Manager otherwise, so the scene
    /// works whatever "Active Input Handling" is set to in Player Settings.
    /// </summary>
    public static class SceneInput
    {
        /// <summary>Digit key 1..9 pressed this frame (top row or keypad).</summary>
        public static bool DigitPressed(int digit)
        {
            if (digit < 1 || digit > 9) return false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                Key top = Key.Digit1 + (digit - 1);
                Key pad = Key.Numpad1 + (digit - 1);
                return kb[top].wasPressedThisFrame || kb[pad].wasPressedThisFrame;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Alpha1 + (digit - 1)) || Input.GetKeyDown(KeyCode.Keypad1 + (digit - 1));
#else
            return false;
#endif
        }

        /// <summary>Letter key pressed this frame ('A'..'Z').</summary>
        public static bool LetterPressed(char letter)
        {
            letter = char.ToUpperInvariant(letter);
            if (letter < 'A' || letter > 'Z') return false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null) return kb[Key.A + (letter - 'A')].wasPressedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.A + (letter - 'A'));
#else
            return false;
#endif
        }

        /// <summary>Letter key held ('A'..'Z').</summary>
        public static bool LetterHeld(char letter)
        {
            letter = char.ToUpperInvariant(letter);
            if (letter < 'A' || letter > 'Z') return false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null) return kb[Key.A + (letter - 'A')].isPressed;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKey(KeyCode.A + (letter - 'A'));
#else
            return false;
#endif
        }

        public static bool CtrlHeld
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                var kb = Keyboard.current;
                if (kb != null) return kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
                return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
#else
                return false;
#endif
            }
        }

        /// <summary>Mouse position in screen pixels (origin bottom-left).</summary>
        public static Vector2 MousePosition
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                var m = Mouse.current;
                if (m != null) return m.position.ReadValue();
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
                return Input.mousePosition;
#else
                return Vector2.zero;
#endif
            }
        }

        public static bool ShiftHeld
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                var kb = Keyboard.current;
                if (kb != null) return kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
                return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#else
                return false;
#endif
            }
        }

        /// <summary>Mouse button held: 0 = left, 1 = right, 2 = middle.</summary>
        public static bool MouseHeld(int button)
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            if (m != null)
            {
                switch (button)
                {
                    case 0: return m.leftButton.isPressed;
                    case 1: return m.rightButton.isPressed;
                    case 2: return m.middleButton.isPressed;
                    default: return false;
                }
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetMouseButton(button);
#else
            return false;
#endif
        }

        /// <summary>Mouse movement this frame in pixels.</summary>
        public static Vector2 MouseDelta
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                var m = Mouse.current;
                if (m != null) return m.delta.ReadValue();
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
                // Legacy axes are roughly "pixels / 20"; scale to match the Input System delta.
                return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 20f;
#else
                return Vector2.zero;
#endif
            }
        }

        /// <summary>Scroll wheel this frame, in "notches" (positive = away from the user).</summary>
        public static float Scroll
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                var m = Mouse.current;
                if (m != null)
                {
                    // Windows reports 120 per notch, other platforms report ~1 per notch.
                    float y = m.scroll.ReadValue().y;
                    return Mathf.Abs(y) >= 20f ? y / 120f : y;
                }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
                return Input.mouseScrollDelta.y;
#else
                return 0f;
#endif
            }
        }
    }
}
