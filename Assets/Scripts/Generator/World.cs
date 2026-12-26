using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering.Universal;



// Splits the world into chunks, culls them, and spreads shadow work over time.
[DefaultExecutionOrder(-50)]
public class WorldManager : MonoBehaviour, ILateTick
{
    [SerializeField] private Chunk_Settings chunk = new Chunk_Settings();
    [SerializeField] private Shadow_Settings shadow = new Shadow_Settings();
    [Tooltip("Empty = Camera.main. Should be orthographic.")]
    [SerializeField] private Camera viewCamera;

    private static WorldManager instance;
    private static bool quitting;

    private readonly Dictionary<Vector2Int, List<IChunkItem>> chunks = new Dictionary<Vector2Int, List<IChunkItem>>();
    private readonly Dictionary<IChunkItem, Vector2Int> where = new Dictionary<IChunkItem, Vector2Int>();
    private readonly List<IChunkItem> dynamics = new List<IChunkItem>();
    private readonly List<ShadowCaster> casters = new List<ShadowCaster>(); // visible only
    private RectInt visible;
    private float cullTimer, shadowTimer;
    private int cursor;

    public Shadow_Settings Shadows => shadow;

    // Null while the game is closing.
    public static WorldManager Instance
    {
        get
        {
            if (instance == null && !quitting && Application.isPlaying)
            {
                instance = FindAnyObjectByType<WorldManager>();
                if (instance == null) instance = new GameObject(nameof(WorldManager)).AddComponent<WorldManager>();
            }
            return instance;
        }
    }

    // For OnDisable: never creates one.
    public static WorldManager Existing => instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        quitting = false;
        Application.quitting -= OnQuit;
        Application.quitting += OnQuit;
    }

    private static void OnQuit() => quitting = true;

    private void Awake()
    {
        if (instance != null && instance != this) Destroy(this);
        else instance = this;
    }

    private void OnEnable() => TickManager.AddTick(this);
    private void OnDisable() => TickManager.RemoveTick(this);

    #region Chunks
    public Vector2Int ChunkOf(Vector2 world)
        => new Vector2Int(Mathf.FloorToInt(world.x / chunk.Size), Mathf.FloorToInt(world.y / chunk.Size));

    public void Register(IChunkItem item)
    {
        if (item == null || where.ContainsKey(item)) return;
        Vector2Int key = ChunkOf(item.Position);
        Add(item, key);
        if (item.IsDynamic) dynamics.Add(item);
        item.SetVisible(visible.Contains(key));
    }

    public void Unregister(IChunkItem item)
    {
        if (item == null || !where.TryGetValue(item, out Vector2Int key)) return;
        chunks[key].Remove(item);
        where.Remove(item);
        dynamics.Remove(item);
        item.SetVisible(false);
    }

    private void Add(IChunkItem item, Vector2Int key)
    {
        if (!chunks.TryGetValue(key, out List<IChunkItem> list)) chunks[key] = list = new List<IChunkItem>();
        list.Add(item);
        where[item] = key;
    }
    #endregion

    #region Culling
    public void LateTick(float dt)
    {
        if ((cullTimer -= dt) <= 0f)
        {
            cullTimer = chunk.CullInterval;
            Cull();
        }
        if ((shadowTimer -= dt) <= 0f)
        {
            shadowTimer = shadow.StepInterval;
            StepShadows();
        }
    }

    private void Cull()
    {
        // Moving objects may have crossed into another chunk.
        foreach (IChunkItem item in dynamics)
        {
            Vector2Int key = ChunkOf(item.Position), old = where[item];
            if (key == old) continue;
            chunks[old].Remove(item);
            Add(item, key);
            item.SetVisible(visible.Contains(key));
        }

        Camera cam = viewCamera != null ? viewCamera : Camera.main;
        if (cam == null) return;

        Vector2 half = new Vector2(cam.orthographicSize * cam.aspect, cam.orthographicSize);
        Vector2 centre = cam.transform.position;
        Vector2Int min = ChunkOf(centre - half) - Vector2Int.one * chunk.Margin;
        Vector2Int max = ChunkOf(centre + half) + Vector2Int.one * (chunk.Margin + 1);
        var next = new RectInt(min.x, min.y, max.x - min.x, max.y - min.y);
        if (next.Equals(visible)) return;

        // Only chunks that entered or left the view are touched.
        Toggle(visible, next, false);
        Toggle(next, visible, true);
        visible = next;
    }

    private void Toggle(RectInt area, RectInt except, bool show)
    {
        for (int y = area.yMin; y < area.yMax; y++)
            for (int x = area.xMin; x < area.xMax; x++)
            {
                var key = new Vector2Int(x, y);
                if (except.Contains(key) || !chunks.TryGetValue(key, out List<IChunkItem> list)) continue;
                foreach (IChunkItem item in list) item.SetVisible(show);
            }
    }
    #endregion

    #region Shadow budget
    internal void Track(ShadowCaster caster)
    {
        if (caster.Index >= 0) return;
        caster.Index = casters.Count;
        casters.Add(caster);
    }

    internal void Untrack(ShadowCaster caster)
    {
        int i = caster.Index;
        if (i < 0) return;
        ShadowCaster last = casters[casters.Count - 1];
        casters[i] = last;
        last.Index = i;
        casters.RemoveAt(casters.Count - 1);
        caster.Index = -1;
    }

    // Round robin: a few casters per step, within a time limit.
    private void StepShadows()
    {
        long start = Stopwatch.GetTimestamp();
        long budget = (long)(shadow.BudgetMs * Stopwatch.Frequency / 1000f);
        int count = Mathf.Min(shadow.MaxPerStep, casters.Count);

        for (int n = 0; n < count; n++)
        {
            cursor = (cursor + 1) % casters.Count;
            casters[cursor].Refresh(shadow);
            if (Stopwatch.GetTimestamp() - start >= budget) break;
        }
    }
    #endregion
}
public interface IChunkItem
{
    Vector2 Position { get; }
    bool IsDynamic { get; } // true = may move to another chunk
    void SetVisible(bool visible);
}

[Serializable]
public class Chunk_Settings
{
    [Min(4f)] public float Size = 16f;
    [Tooltip("Extra chunks around the camera, so long shadows don't pop.")]
    [Range(0, 3)] public int Margin = 1;
    [Min(0.02f)] public float CullInterval = 0.15f;
}

[Serializable]
public class Shadow_Settings
{
    [Min(0.01f)] public float StepInterval = 0.05f;
    [Min(1)] public int MaxPerStep = 150;
    [Range(0.2f, 8f)] public float BudgetMs = 1.5f;
    public int SortingOrder = -60;
    [Tooltip("Width at the far end compared with the base.")]
    [Range(0.5f, 2f)] public float TipWidth = 1.25f;
    [Tooltip("Darkness at the far end compared with the base.")]
    [Range(0f, 1f)] public float TipFade = 0.3f;
}