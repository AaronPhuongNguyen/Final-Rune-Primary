using System;
using System.Collections.Generic;
using UnityEngine;

// The only class with Unity's update methods. Creates itself when the game starts.
public class TickManager : MonoBehaviour
{
    private const float MinSpeed = 0.25f;
    private const float MaxSpeed = 3f;

    private static readonly List<ITick> ticks = new List<ITick>();
    private static readonly List<IFixTick> fixTicks = new List<IFixTick>();
    private static readonly List<ILateTick> lateTicks = new List<ILateTick>();

    public static bool IsPaused { get; private set; }
    public static float Speed { get; private set; } = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ResetState()
    {
        ticks.Clear();
        fixTicks.Clear();
        lateTicks.Clear();
        IsPaused = false;
        Speed = 1f;
    }

    // After the scene, so a TickManager already placed there is not duplicated.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        TickManager manager = FindAnyObjectByType<TickManager>();
        if (manager == null) manager = new GameObject(nameof(TickManager)).AddComponent<TickManager>();
        manager.transform.SetParent(null);
        DontDestroyOnLoad(manager.gameObject);
    }

    #region Register
    // Adds the object to every tick list whose interface it implements.
    public static void AddTick(object target)
    {
        Add(ticks, target as ITick);
        Add(fixTicks, target as IFixTick);
        Add(lateTicks, target as ILateTick);
    }

    public static void RemoveTick(object target)
    {
        Remove(ticks, target as ITick);
        Remove(fixTicks, target as IFixTick);
        Remove(lateTicks, target as ILateTick);
    }

    private static void Add<T>(List<T> list, T item) where T : class
    {
        if (item != null && !list.Contains(item)) list.Add(item);
    }

    // Only empties the slot, so removing during a tick is safe.
    private static void Remove<T>(List<T> list, T item) where T : class
    {
        if (item == null) return;

        int index = list.IndexOf(item);
        if (index >= 0) list[index] = null;
    }
    #endregion

    #region Time Control
    public static void PauseTick() => IsPaused = true;
    public static void ResumeTick() => IsPaused = false;
    public static void SetSpeed(float speed) => Speed = Mathf.Clamp(speed, MinSpeed, MaxSpeed);
    public static void SpeedUp() => SetSpeed(Speed * 2f);
    public static void SpeedDown() => SetSpeed(Speed * 0.5f);
    #endregion

    #region Loop
    private void Update() => Run(ticks, (t, dt) => t.Tick(dt), Time.deltaTime);
    private void FixedUpdate() => Run(fixTicks, (t, dt) => t.FixTick(dt), Time.fixedDeltaTime);
    private void LateUpdate() => Run(lateTicks, (t, dt) => t.LateTick(dt), Time.deltaTime);

    private static void Run<T>(List<T> list, Action<T, float> call, float deltaTime) where T : class
    {
        if (IsPaused) return;

        float dt = deltaTime * Speed;
        int count = list.Count; // items added now start next frame

        for (int i = 0; i < count; i++)
            if (list[i] != null) call(list[i], dt);

        list.RemoveAll(item => item == null);
    }
    #endregion
}

// Replaces Update.
public interface ITick
{
    void Tick(float dt);
}

// Replaces FixedUpdate.
public interface IFixTick
{
    void FixTick(float dt);
}

// Replaces LateUpdate.
public interface ILateTick
{
    void LateTick(float dt);
}