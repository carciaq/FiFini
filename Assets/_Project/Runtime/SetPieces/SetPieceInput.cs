using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fifini.Runtime.SetPieces
{
    /// <summary>Set-piece shortcut keys. Chosen to stay clear of B2 (K/R/O), B4 (1–9, C, L, W/A/S/D/Q/E, Shift),
    /// B5 (F1–F5) and B6 (Tab, H, Space, N, T, comma, period, brackets).</summary>
    public enum SetPieceKey { Place, Target, Kick, ToggleHeight, PowerUp, PowerDown, CurveLeft, CurveRight, Cancel }

    /// <summary>
    /// Mouse and keyboard for the set pieces, with the Input System when its backend is enabled and the legacy Input
    /// Manager otherwise (same pattern as SceneInput / UIInput). Left clicks only: the free orbit camera uses the right
    /// and middle buttons, so placing the ball or picking a target never orbits the camera. Clicks over the UI Toolkit
    /// panel are ignored (<see cref="PointerOverUI"/>).
    /// </summary>
    public static class SetPieceInput
    {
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

        public static bool LeftClicked
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                var m = Mouse.current;
                if (m != null) return m.leftButton.wasPressedThisFrame;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
                return Input.GetMouseButtonDown(0);
#else
                return false;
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

        public static bool Pressed(SetPieceKey key)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                switch (key)
                {
                    case SetPieceKey.Place: return kb.pKey.wasPressedThisFrame;
                    case SetPieceKey.Target: return kb.gKey.wasPressedThisFrame;
                    case SetPieceKey.Kick: return kb.xKey.wasPressedThisFrame;
                    case SetPieceKey.ToggleHeight: return kb.vKey.wasPressedThisFrame;
                    case SetPieceKey.PowerUp: return kb.upArrowKey.wasPressedThisFrame;
                    case SetPieceKey.PowerDown: return kb.downArrowKey.wasPressedThisFrame;
                    case SetPieceKey.CurveLeft: return kb.leftArrowKey.wasPressedThisFrame;
                    case SetPieceKey.CurveRight: return kb.rightArrowKey.wasPressedThisFrame;
                    case SetPieceKey.Cancel: return kb.escapeKey.wasPressedThisFrame;
                }
                return false;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            switch (key)
            {
                case SetPieceKey.Place: return Input.GetKeyDown(KeyCode.P);
                case SetPieceKey.Target: return Input.GetKeyDown(KeyCode.G);
                case SetPieceKey.Kick: return Input.GetKeyDown(KeyCode.X);
                case SetPieceKey.ToggleHeight: return Input.GetKeyDown(KeyCode.V);
                case SetPieceKey.PowerUp: return Input.GetKeyDown(KeyCode.UpArrow);
                case SetPieceKey.PowerDown: return Input.GetKeyDown(KeyCode.DownArrow);
                case SetPieceKey.CurveLeft: return Input.GetKeyDown(KeyCode.LeftArrow);
                case SetPieceKey.CurveRight: return Input.GetKeyDown(KeyCode.RightArrow);
                case SetPieceKey.Cancel: return Input.GetKeyDown(KeyCode.Escape);
            }
            return false;
#else
            return false;
#endif
        }

        static readonly List<UIDocument> Documents = new List<UIDocument>();
        static float _nextScan;

        /// <summary>True if the screen point is over a pickable element of any UI Toolkit document (panel, buttons,
        /// timeline). Full-screen roots with picking mode Ignore do not count.</summary>
        public static bool PointerOverUI(Vector2 screenPosition)
        {
            if (Time.unscaledTime >= _nextScan || Documents.Count == 0)
            {
                _nextScan = Time.unscaledTime + 2f;
                Documents.Clear();
                Documents.AddRange(Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None));
            }
            foreach (var doc in Documents)
            {
                if (doc == null || !doc.isActiveAndEnabled) continue;
                var root = doc.rootVisualElement;
                var panel = root != null ? root.panel : null;
                if (panel == null) continue;
                // Screen space has its origin bottom-left, panels top-left.
                Vector2 flipped = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
                Vector2 local = RuntimePanelUtils.ScreenToPanel(panel, flipped);
                var picked = panel.Pick(local);
                if (picked != null && picked != root && picked != panel.visualTree) return true;
            }
            return false;
        }
    }
}
