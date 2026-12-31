using System.Collections.Generic;
using UnityEngine;

// Creates itself when the game starts, so nothing needs to be placed in the scene.
public class PoolingManager : MonoBehaviour
{
    private const float CheckInterval = 1f;

    // Inactive objects waiting to be reused, grouped by prefab.
    private static readonly Dictionary<GameObject, Stack<GameObject>> pool = new Dictionary<GameObject, Stack<GameObject>>();
    // Every object made here, and the prefab it came from.
    private static readonly Dictionary<GameObject, GameObject> prefabOf = new Dictionary<GameObject, GameObject>();
    // Objects currently in use.
    private static readonly HashSet<GameObject> subscribers = new HashSet<GameObject>();

    private readonly List<GameObject> stale = new List<GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Create()
    {
        pool.Clear();
        prefabOf.Clear();
        subscribers.Clear();

        var holder = new GameObject(nameof(PoolingManager));
        DontDestroyOnLoad(holder);
        holder.AddComponent<PoolingManager>();
    }

    private void Start() => InvokeRepeating(nameof(Sweep), CheckInterval, CheckInterval);

    // Return an object to the pool.
    public static void addToPool(GameObject obj)
    {
        if (obj == null) return;

        if (!prefabOf.TryGetValue(obj, out GameObject prefab))
        {
            Destroy(obj); // not made by the pool
            return;
        }

        if (!subscribers.Remove(obj)) return; // already pooled

        obj.SetActive(false);

        if (!pool.TryGetValue(prefab, out var stack))
            pool[prefab] = stack = new Stack<GameObject>();

        stack.Push(obj);
    }

    // Take an object out of the pool, or create one if none is free.
    public static GameObject RemoveFromPool(GameObject prefab, Vector2 position)
    {
        GameObject obj = null;

        if (pool.TryGetValue(prefab, out var stack))
            while (obj == null && stack.Count > 0)
                obj = stack.Pop(); // skips destroyed objects

        if (obj == null)
        {
            obj = Instantiate(prefab, position, Quaternion.identity);
            prefabOf[obj] = prefab;
        }

        obj.transform.position = position;
        obj.SetActive(true);
        subscribers.Add(obj);
        return obj;
    }

    // Returns subscribers that were switched off without being removed.
    private void Sweep()
    {
        stale.Clear();
        foreach (var obj in subscribers)
            if (obj == null || !obj.activeSelf) stale.Add(obj);

        foreach (var obj in stale)
        {
            if (obj == null) // destroyed elsewhere
            {
                subscribers.Remove(obj);
                prefabOf.Remove(obj);
            }
            else addToPool(obj);
        }
    }
}