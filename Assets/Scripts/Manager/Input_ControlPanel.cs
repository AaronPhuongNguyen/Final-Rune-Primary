using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;

// Reads devices and on-screen controls, and only sends to GameInput.
public class GameControlPanel : MonoBehaviour
{
    [Tooltip("Turn off for touch controls.")]
    [SerializeField] private bool keyboardAndMouse = true;
    [SerializeField] private KeyMapBinding keys = new KeyMapBinding();

    private Vector2 moveStick, aimStick;
    private bool attackButtonHeld;

    #region On-screen Controls
    // Joysticks: send the value while dragged, and zero on release.
    public void SetMoveStick(Vector2 value) => moveStick = value;

    public void SetAimStick(Vector2 value)
    {
        aimStick = value;
        if (value == Vector2.zero) GameInput.AimDirection(Vector2.zero);
    }

    // Fire button: PointerDown and PointerUp.
    public void HoldAttack1() => attackButtonHeld = true;
    public void ReleaseAttack1() => attackButtonHeld = false;

    // Tap buttons: OnClick.
    public void PressAttack2() => Send(GameInput.Attack2);
    public void PressSkill1() => Send(GameInput.Skill1);
    public void PressSkill2() => Send(GameInput.Skill2);
    public void PressReload() => Send(GameInput.Reload);
    public void PressInteract() => Send(GameInput.Interact);
    public void PressZoomIn() { if (!TickManager.IsPaused) GameInput.Zoom(1f); }
    public void PressZoomOut() { if (!TickManager.IsPaused) GameInput.Zoom(-1f); }

    public void ReleaseAll()
    {
        SetMoveStick(Vector2.zero);
        SetAimStick(Vector2.zero);
        ReleaseAttack1();
    }
    #endregion

    #region Unity
    private void Update()
    {
        if (TickManager.IsPaused) return; // Update doesn't pause by itself

        Vector2 move = moveStick;
        bool attack = attackButtonHeld;

        if (aimStick != Vector2.zero) GameInput.AimDirection(aimStick);

        if (keyboardAndMouse) ReadDevices(ref move, ref attack);

        GameInput.Move(move);
        if (attack) GameInput.Attack1(); // after aim, so shots use this frame's aim
    }

    private void OnDisable() => ReleaseAll();

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) ReleaseAll(); // PointerUp can get lost
    }
    #endregion

    #region Keyboard & Mouse
    private void ReadDevices(ref Vector2 move, ref bool attack)
    {
        Vector2 axes = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        if (axes != Vector2.zero) move = axes;

        if (aimStick == Vector2.zero) GameInput.AimScreen(Input.mousePosition);

        float zoom = 0f;

        // Clicks and scrolls on UI must not reach the game.
        if (!IsPointerOverUI())
        {
            attack |= Input.GetMouseButton(keys.Attack1MouseIndex);
            if (Input.GetMouseButtonDown(keys.Attack2MouseIndex)) PressAttack2();
            zoom = Mathf.Clamp(Input.mouseScrollDelta.y, -3f, 3f);
        }

        if (Pressed(keys.ZoomInKey, keys.ZoomInNumpadKey)) zoom += 1f;
        if (Pressed(keys.ZoomOutKey, keys.ZoomOutNumpadKey)) zoom -= 1f;
        if (zoom != 0f) GameInput.Zoom(zoom);

        if (Pressed(keys.Skill1Key, keys.Skill1NumpadKey)) PressSkill1();
        if (Pressed(keys.Skill2Key, keys.Skill2NumpadKey)) PressSkill2();
        if (Input.GetKeyDown(keys.ReloadKey)) PressReload();
        if (Input.GetKeyDown(keys.InteractKey)) PressInteract();
    }

    private static void Send(Action input)
    {
        if (!TickManager.IsPaused) input();
    }

    private static bool Pressed(KeyCode key, KeyCode alternative)
        => Input.GetKeyDown(key) || Input.GetKeyDown(alternative);

    private static bool IsPointerOverUI()
        => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    #endregion
}

[Serializable]
public class KeyMapBinding
{
    [FormerlySerializedAs("BasicAttackMouseIndex")] public int Attack1MouseIndex = 0; // left mouse
    [FormerlySerializedAs("HeavyAttackMouseIndex")] public int Attack2MouseIndex = 1; // right mouse
    public KeyCode Skill1Key = KeyCode.Alpha1;
    public KeyCode Skill1NumpadKey = KeyCode.Keypad1;
    public KeyCode Skill2Key = KeyCode.Alpha2;
    public KeyCode Skill2NumpadKey = KeyCode.Keypad2;
    public KeyCode ReloadKey = KeyCode.R;
    public KeyCode InteractKey = KeyCode.F;
    public KeyCode ZoomInKey = KeyCode.Equals;
    public KeyCode ZoomInNumpadKey = KeyCode.KeypadPlus;
    public KeyCode ZoomOutKey = KeyCode.Minus;
    public KeyCode ZoomOutNumpadKey = KeyCode.KeypadMinus;
}