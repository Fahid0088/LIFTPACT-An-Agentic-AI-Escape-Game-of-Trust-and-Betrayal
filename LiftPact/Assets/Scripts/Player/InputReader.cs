using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LiftPact.Player
{
    /// <summary>
    /// One place that reads raw input. Gameplay scripts ask this class instead of touching devices,
    /// so touch controls can be added later by changing only this file.
    /// </summary>
    public static class InputReader
    {
#if ENABLE_INPUT_SYSTEM
        public static Vector2 Move
        {
            get
            {
                var k = Keyboard.current;
                if (k == null) return Vector2.zero;
                float x = (k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0);
                float y = (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0);
                return Vector2.ClampMagnitude(new Vector2(x, y), 1f);
            }
        }

        /// <summary>Mouse movement in pixels this frame (already frame-rate independent).</summary>
        public static Vector2 LookDelta => Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero;

        public static bool SprintHeld => Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
        public static bool InteractPressed => Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
        public static bool PausePressed => Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        public static bool DebugTogglePressed => Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame;
        public static bool InventoryTogglePressed => Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
        public static bool ClickPressed => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        public static bool InspectorTogglePressed => Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame;
        public static bool TellMenuPressed => Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame;
        public static bool PactMenuPressed => Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame;
        public static bool FlashlightTogglePressed => Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame;
        public static bool LedgerPressed => Keyboard.current != null && Keyboard.current.lKey.wasPressedThisFrame;
        public static bool DossierPressed => Keyboard.current != null && Keyboard.current.jKey.wasPressedThisFrame;
        public static bool BoardPressed => Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame;
        public static bool FlashlightHeld => Keyboard.current != null && Keyboard.current.fKey.isPressed;
        public static bool ExportPressed => Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame;
        public static bool DismissPressed => Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame;
        public static bool SkipPressed => Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
        public static bool ResearchTogglePressed => Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame;
        /// <summary>Held to free the mouse for debug panels (Agent Inspector).</summary>
        public static bool DebugCursorHeld => Keyboard.current != null && Keyboard.current.leftAltKey.isPressed;
        public static Vector2 PointerPosition => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;

        /// <summary>Number key 1..9 pressed this frame (top row or numpad), or 0.</summary>
        public static int NumberPressed
        {
            get
            {
                var k = Keyboard.current;
                if (k == null) return 0;
                for (int i = 1; i <= 9; i++)
                {
                    var top = k[(Key)((int)Key.Digit1 + i - 1)];
                    var pad = k[(Key)((int)Key.Numpad1 + i - 1)];
                    if (top.wasPressedThisFrame || pad.wasPressedThisFrame) return i;
                }
                return 0;
            }
        }
#else
        public static Vector2 Move => Vector2.ClampMagnitude(new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")), 1f);
        public static Vector2 LookDelta => new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
        public static bool SprintHeld => Input.GetKey(KeyCode.LeftShift);
        public static bool InteractPressed => Input.GetKeyDown(KeyCode.E);
        public static bool PausePressed => Input.GetKeyDown(KeyCode.Escape);
        public static bool DebugTogglePressed => Input.GetKeyDown(KeyCode.F1);
        public static bool InventoryTogglePressed => Input.GetKeyDown(KeyCode.Tab);
        public static bool ClickPressed => Input.GetMouseButtonDown(0);
        public static bool InspectorTogglePressed => Input.GetKeyDown(KeyCode.F2);
        public static bool TellMenuPressed => Input.GetKeyDown(KeyCode.F3);
        public static bool PactMenuPressed => Input.GetKeyDown(KeyCode.P);
        public static bool FlashlightTogglePressed => Input.GetKeyDown(KeyCode.F);
        public static bool LedgerPressed => Input.GetKeyDown(KeyCode.L);
        public static bool DossierPressed => Input.GetKeyDown(KeyCode.J);
        public static bool BoardPressed => Input.GetKeyDown(KeyCode.B);
        public static bool FlashlightHeld => Input.GetKey(KeyCode.F);
        public static bool ExportPressed => Input.GetKeyDown(KeyCode.F9);
        public static bool DismissPressed => Input.GetKeyDown(KeyCode.Q);
        public static bool SkipPressed => Input.GetKeyDown(KeyCode.Space);
        public static bool ResearchTogglePressed => Input.GetKeyDown(KeyCode.F10);
        public static bool DebugCursorHeld => Input.GetKey(KeyCode.LeftAlt);
        public static Vector2 PointerPosition => Input.mousePosition;
        public static int NumberPressed
        {
            get
            {
                for (int i = 1; i <= 9; i++)
                    if (Input.GetKeyDown(KeyCode.Alpha0 + i) || Input.GetKeyDown(KeyCode.Keypad0 + i)) return i;
                return 0;
            }
        }
#endif
    }
}
