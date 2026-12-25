using System;
using UnityEngine;

// The event hub. Sources call the methods, gameplay listens to the events.
public static class GameInput
{
    #region Movement & Aim
    public static event Action<Vector2> IsGotInput;  // move direction, only while moving
    public static event Action<Vector2> AimAtScreen; // cursor position (mouse)
    public static event Action<Vector2> AimToward;   // direction (stick), zero = released

    public static void Move(Vector2 direction)
    {
        if (direction != Vector2.zero) IsGotInput?.Invoke(Vector2.ClampMagnitude(direction, 1f).normalized);
    }

    public static void AimScreen(Vector2 screenPosition) => AimAtScreen?.Invoke(screenPosition);
    public static void AimDirection(Vector2 direction) => AimToward?.Invoke(direction.normalized);
    #endregion

    #region Combat
    public static event Action Attack1Cast, Attack2Cast; // Attack1 repeats while held
    public static event Action Skill1Cast, Skill2Cast;
    public static event Action ReloadCast, InteractCast;

    public static void Attack1() => Attack1Cast?.Invoke();
    public static void Attack2() => Attack2Cast?.Invoke();
    public static void Skill1() => Skill1Cast?.Invoke();
    public static void Skill2() => Skill2Cast?.Invoke();
    public static void Reload() => ReloadCast?.Invoke();
    public static void Interact() => InteractCast?.Invoke();
    #endregion

    #region Camera
    public static event Action<float> ZoomCast; // positive = zoom in

    public static void Zoom(float steps) => ZoomCast?.Invoke(steps);
    #endregion

    // Supports "Enter Play Mode" without domain reload.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        IsGotInput = AimAtScreen = AimToward = null;
        Attack1Cast = Attack2Cast = Skill1Cast = Skill2Cast = ReloadCast = InteractCast = null;
        ZoomCast = null;
    }
}