using System;
using UnityEngine;

public static class GameInput
{
    #region Movement
    public static Action<Vector2> IsGotInput;

    public static float GetX() => Input.GetAxisRaw("Horizontal");
    public static float GetY() => Input.GetAxisRaw("Vertical");

    public static Vector2 GetVector2Input()
    {
        Vector2 v = new Vector2(GetX(), GetY()).normalized;
        IsGotInput?.Invoke(v);
        return v;
    }
    #endregion

    #region Combat
    public static Action Attack1Cast, Attack2Cast;
    public static Action Skill1Cast, Skill2Cast;

    public static bool GetMouseHeld(int index) => Input.GetMouseButton(index);
    public static bool GetMouseClick(int index) => Input.GetMouseButtonDown(index);
    public static bool GetKeyClick(KeyCode key, KeyCode alternative)
        => Input.GetKeyDown(key) || Input.GetKeyDown(alternative);
    #endregion
}