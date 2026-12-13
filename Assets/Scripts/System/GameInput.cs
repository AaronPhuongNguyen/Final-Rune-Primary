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
        Vector2 v = new Vector2(GetX(), GetY());
        v.Normalize();
        IsGotInput?.Invoke(v);
        return v;
    }
    #endregion

    #region Combat
    public static Action BasicAttackCast, HeavyAttackCast;
    public static Action NormalSkillCast, BurstSkillCast;

    public static void GetMouseHeld(int index) => Input.GetMouseButton(index);
    public static void GetMouseClick(int index) => Input.GetMouseButtonDown(index);
    #endregion
}