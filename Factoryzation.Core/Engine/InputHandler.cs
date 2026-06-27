using System;
using Silk.NET.Input;
using Silk.NET.Windowing;
using System.Numerics;
using Factoryzation.Core.Math;

namespace Factoryzation.Core.Engine;

public sealed class InputHandler
{
    private const int HotbarSize = 9;
    private const float DoubleSpaceWindow = 0.3f;

    public bool MouseCaptured { get; private set; }
    public int SelectedSlot { get; private set; }
    public bool InventoryOpen { get; private set; }
    public int CreativeScrollOffset { get; private set; }

    public float Yaw { get; private set; }
    public float Pitch { get; private set; }

    public bool JumpPressed { get; private set; }
    public bool SprintHeld { get; private set; }
    public bool CrouchHeld { get; private set; }
    public bool FlyUpHeld { get; private set; }
    public bool FlyDownHeld { get; private set; }
    public bool FlyToggledThisFrame { get; private set; }
    public bool LeftClickedThisFrame { get; private set; }
    public bool RightClickedThisFrame { get; private set; }
    public bool LeftButtonDown { get; private set; }
    public bool RightButtonDown { get; private set; }
    public Vector2 LastMousePos { get; private set; }

    private bool _lastSpaceState;
    private float _doubleSpaceTimer;

    public event Action? EscapePressed;
    public event Action? InventoryToggled;
    public event Action? FullscreenToggled;
    public event Action? FpsToggled;
    public event Action? ReloadTriggered;
    public event Action? ScaleUp;
    public event Action? ScaleDown;
    public event Action<int>? HotbarSlotChanged;
    public event Action<bool>? CursorModeChanged;

    public void OnKeyDown(IKeyboard keyboard, Key key, int code, GameState gameState, bool inventoryOpen)
    {
        if (key == Key.Escape)
        {
            EscapePressed?.Invoke();
            return;
        }

        if (gameState != GameState.Playing) return;

        if (key == Key.E)
        {
            InventoryOpen = !inventoryOpen;
            InventoryToggled?.Invoke();
            return;
        }

        if (inventoryOpen) return;

        if (key == Key.F1)
        {
            MouseCaptured = !MouseCaptured;
            CursorModeChanged?.Invoke(MouseCaptured);
        }
        if (key == Key.F11)
            FullscreenToggled?.Invoke();
        if (key == Key.F3)
            FpsToggled?.Invoke();

        int slot = key switch
        {
            Key.Number1 => 0,
            Key.Number2 => 1,
            Key.Number3 => 2,
            Key.Number4 => 3,
            Key.Number5 => 4,
            Key.Number6 => 5,
            Key.Number7 => 6,
            Key.Number8 => 7,
            Key.Number9 => 8,
            _ => -1
        };
        if (slot >= 0)
        {
            SelectedSlot = slot;
            HotbarSlotChanged?.Invoke(slot);
        }

        if (key == Key.R)
            ReloadTriggered?.Invoke();
        if (key == Key.Equal)
            ScaleUp?.Invoke();
        if (key == Key.Minus)
            ScaleDown?.Invoke();
    }

    public void OnMouseDown(IMouse mouse, MouseButton button)
    {
        if (button == MouseButton.Left)
            LeftClickedThisFrame = true;
        if (button == MouseButton.Right)
            RightClickedThisFrame = true;
    }

    public void OnMouseUp(IMouse mouse, MouseButton button)
    {
    }

    public void OnMouseMove(IMouse mouse, Vector2 position, float sensitivity)
    {
        if (MouseCaptured)
        {
            float deltaX = position.X - LastMousePos.X;
            float deltaY = position.Y - LastMousePos.Y;
            Yaw += deltaX * sensitivity;
            Pitch -= deltaY * sensitivity;
            Pitch = MathHelper.Clamp(Pitch, -89f, 89f);
        }
        LastMousePos = position;
    }

    public void OnMouseScroll(IMouse mouse, ScrollWheel scroll, bool inventoryOpen)
    {
        if (inventoryOpen)
        {
            int scrollDelta = scroll.Y > 0 ? -1 : scroll.Y < 0 ? 1 : 0;
            CreativeScrollOffset += scrollDelta;
            if (CreativeScrollOffset < 0) CreativeScrollOffset = 0;
            return;
        }

        int delta = scroll.Y > 0 ? 1 : scroll.Y < 0 ? -1 : 0;
        if (delta != 0)
            SelectedSlot = ((SelectedSlot - delta) % HotbarSize + HotbarSize) % HotbarSize;
    }

    public void UpdateMovementInput(IKeyboard? keyboard, bool isFlying, bool isGrounded)
    {
        bool spaceHeld = keyboard?.IsKeyPressed(Key.Space) ?? false;
        JumpPressed = spaceHeld && !_lastSpaceState;
        _lastSpaceState = spaceHeld;

        if (isFlying)
        {
            if (JumpPressed)
            {
                if (_doubleSpaceTimer > 0f)
                {
                    FlyToggledThisFrame = true;
                    _doubleSpaceTimer = 0f;
                }
                else
                {
                    _doubleSpaceTimer = DoubleSpaceWindow;
                }
            }
            _doubleSpaceTimer = MathF.Max(0f, _doubleSpaceTimer - 0.016f);
        }

        SprintHeld = keyboard?.IsKeyPressed(Key.ControlLeft) ?? false;
        CrouchHeld = keyboard?.IsKeyPressed(Key.ShiftLeft) ?? false;

        FlyUpHeld = isFlying && spaceHeld;
        FlyDownHeld = isFlying && CrouchHeld;
    }

    public void PostUpdate()
    {
        LeftButtonDown = LeftClickedThisFrame;
        RightButtonDown = RightClickedThisFrame;
        LeftClickedThisFrame = false;
        RightClickedThisFrame = false;
        FlyToggledThisFrame = false;
    }

    public void SetMouseCaptured(bool captured, IMouse? mouse, Vector2? lastPos)
    {
        MouseCaptured = captured;
        if (mouse != null)
        {
            mouse.Cursor.CursorMode = captured ? CursorMode.Disabled : CursorMode.Normal;
        }
        if (lastPos.HasValue)
            LastMousePos = lastPos.Value;
    }
}
