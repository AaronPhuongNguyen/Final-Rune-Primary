using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

// Splits the map into chunks, shows those around the target, and spreads shadow work over time.
[DefaultExecutionOrder(-50)]
public class ChunkManager : MonoBehaviour, ILateTick
{
    [SerializeField] private Chunk_Settings chunk = new Chunk_Settings();
    [SerializeField] private Shadow_Settings shadow = new Shadow_Settings();
    [Tooltip("Chunks are shown around this. Empty = show all chunks.")]
    [SerializeField] private Transform target;

    private static ChunkManager instance;
    private static bool quitting;

    private readonly Dictionary<Vector2Int, List<IChunkItem>> chunks = new Dictionary<Vector2Int, List<IChunkItem>>();
    private readonly Dictionary<IChunkItem, Vector2Int> where = new Dictionary<IChunkItem, Vector2Int>();
    private readonly List<IChunkItem> dynamics = new List<IChunkItem>();
    private readonly List<ShadowCaster> casters = new List<ShadowCaster>(); // visible only
    private readonly List<IChunkItem> changed = new List<IChunkItem>(); // used by Cull
    private RectInt visible;
    private bool showAll;
    private float cullTimer, shadowTimer;
    private int cursor;

    public Shadow_Settings Shadows => shadow;
    public Transform Target => target;

    // Null while the game is closing.
    public static ChunkManager Instance
    {
        get
        {
            if (instance == null && !quitting && Application.isPlaying)
            {
                instance = FindAnyObjectByType<ChunkManager>();
                if (instance == null) instance = new GameObject(nameof(ChunkManager)).AddComponent<ChunkManager>();
            }
            return instance;
        }
    }

    // For OnDisable: never creates one.
    public static ChunkManager Existing => instance;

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
        => new Vector2Int(Mathf.FloorToInt(world.x / chunk.Side), Mathf.FloorToInt(world.y / chunk.Side));

    public bool IsShown(Vector2Int key) => showAll || visible.Contains(key);

    public void SetTarget(Transform value)
    {
        target = value;
        Cull();
    }

    public void Register(IChunkItem item)
    {
        if (item == null || where.ContainsKey(item)) return;
        Vector2Int key = ChunkOf(item.Position);
        Add(item, key);
        if (item.IsDynamic) dynamics.Add(item);
        item.SetVisible(IsShown(key));
    }

    public void Unregister(IChunkItem item)
    {
        if (item == null || !where.TryGetValue(item, out Vector2Int key)) return;
        chunks[key].Remove(item);
        where.Remove(item);
        if (item.IsDynamic) dynamics.Remove(item);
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
        changed.Clear();

        // Moving objects may have crossed into another chunk.
        foreach (IChunkItem item in dynamics)
        {
            Vector2Int key = ChunkOf(item.Position), old = where[item];
            if (key == old) continue;
            chunks[old].Remove(item);
            Add(item, key);
            changed.Add(item);
        }

        bool all = target == null;
        RectInt next = visible;
        if (!all)
        {
            Vector2Int centre = ChunkOf(target.position);
            int r = chunk.Radius;
            next = new RectInt(centre.x - r, centre.y - r, r * 2 + 1, r * 2 + 1);
        }

        if (all != showAll || !next.Equals(visible))
        {
            bool wasAll = showAll;
            RectInt previous = visible;
            showAll = all;
            visible = next;

            // Only chunks that changed state are touched.
            foreach (var pair in chunks)
                if ((wasAll || previous.Contains(pair.Key)) != IsShown(pair.Key))
                    changed.AddRange(pair.Value);
        }

        // Done after the loops: SetVisible enables objects, which may register or unregister items.
        for (int i = 0; i < changed.Count; i++)
            if (where.TryGetValue(changed[i], out Vector2Int key))
                changed[i].SetVisible(IsShown(key));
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
    [Tooltip("Chunk width and height in game units (8x8 cells when the cell size is 1).")]
    [Min(1f)] public float Side = 8f;
    [Tooltip("Chunks shown on each side of the target. 1 = 3x3.")]
    [Range(0, 6)] public int Radius = 1;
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