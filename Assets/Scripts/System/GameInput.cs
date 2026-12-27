using System;
using UnityEngine;

// The event hub. Sources call the methods, gameplay listens to the events.
public static class GameInput
{
    public static event Action<Vector2> IsGotInput; // move direction, only while moving

    public static void Move(Vector2 direction)
    {
        if (direction != Vector2.zero) IsGotInput?.Invoke(Vector2.ClampMagnitude(direction, 1f).normalized);
    }

    // Supports "Enter Play Mode" without domain reload.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        IsGotInput = null;
    }
}