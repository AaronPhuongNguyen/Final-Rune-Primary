using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

public class NatureGenerator : MonoBehaviour, ITick
{
    #region Inspector
    [SerializeField] private NatureData database;
    #endregion

    private const int RowsPerStep = 16;
    private const float FrameBudgetMs = 6f;
    private const float GrowthInterval = 60f; // seconds of game time
    private const float GrowthStep = 0.1f;
    private const float MinStartGrowth = 0.1f;
    private const float MaxStartGrowth = 0.8f;

    public event Action Generated;
    public event Action<NatureBody> Removed;
    public bool IsGenerating { get; private set; }
    public int Count { get; private set; }

    private readonly List<NatureBody> bodies = new List<NatureBody>(); // index = id, null = removed
    private int[] idAt; // cell -> id, -1 = empty
    private int width, height;
    private GridGenerator grid;
    private CancellationTokenSource cancel;
    private Transform vegetation, mineral; // containers of the views
    private float growthTimer;

    public static int StepCount(int width, int height) => (height + RowsPerStep - 1) / RowsPerStep;

    #region Tick
    private void OnEnable() => TickManager.AddTick(this);
    private void OnDisable() => TickManager.RemoveTick(this);

    public void Tick(float dt)
    {
        if (IsGenerating || Count == 0) return;
        growthTimer += dt;

        while (growthTimer >= GrowthInterval)
        {
            growthTimer -= GrowthInterval;
            for (int i = 0; i < bodies.Count; i++) bodies[i]?.Grow(GrowthStep);
        }
    }

    public Transform ContainerOf(NatureType type) =>
        type == NatureType.Mineral
            ? EnsureContainer(ref mineral, "Mineral")
            : EnsureContainer(ref vegetation, "Vegetation");

    private Transform EnsureContainer(ref Transform container, string label)
    {
        if (container != null) return container;
        if (this == null) return null; // being destroyed
        container = transform.Find(label);
        if (container == null)
        {
            container = new GameObject(label).transform;
            container.SetParent(transform, false);
        }
        return container;
    }
    #endregion

    #region Generation
    // Call from the main thread. A new call cancels the running one.
    public async Task<bool> GenerateAsync(GridGenerator source, Action step = null, CancellationToken token = default)
    {
        if (source == null || !source.IsReady)
        {
            Debug.LogWarning("NatureGenerator needs a generated GridGenerator.", this);
            return false;
        }
        if (database == null)
        {
            Debug.LogWarning("NatureGenerator has no NatureData assigned.", this);
            return false;
        }

        Clear();
        var run = cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        IsGenerating = true;

        try
        {
            Prepare(source);
            ContainerOf(NatureType.Vegetation);
            ContainerOf(NatureType.Mineral);
            var random = new System.Random(unchecked((int)grid.Seed));
            var offset = new Vector2(random.Next(1000, 10000), random.Next(1000, 10000));
            TerrainType[] cells = grid.CopyCells();
            Vector2Int centre = grid.WorldToCell(Vector2.zero);
            int clearRadius = database.ClearRadius;
            float forestSize = database.ForestSize, forestThreshold = database.ForestThreshold;
            var timer = Stopwatch.StartNew();

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if ((new Vector2Int(x, y) - centre).sqrMagnitude <= clearRadius * clearRadius) continue;

                    TerrainType biome = cells[y * width + x];
                    Biome_Density density = database.DensityOf(biome);
                    if (density == null) continue;

                    bool forest = Mathf.PerlinNoise((x + offset.x) / forestSize,
                                                    (y + offset.y) / forestSize) > forestThreshold;
                    if (random.NextDouble() >= (forest ? density.Forest : density.Open)) continue;

                    NatureEntry pick = database.Pick(biome, forest, (float)random.NextDouble());
                    if (pick == null) continue;
                    float growth = Mathf.Lerp(MinStartGrowth, MaxStartGrowth, (float)random.NextDouble());
                    Add(pick, new Vector2Int(x, y), growth);
                }

                if ((y + 1) % RowsPerStep != 0 && y != height - 1) continue;
                step?.Invoke();
                if (timer.Elapsed.TotalMilliseconds < FrameBudgetMs) continue;
                await Task.Yield();
                if (this == null || run.IsCancellationRequested) return false;
                timer.Restart();
            }

            Debug.Log($"Nature placed: {Count} objects", this);
            Generated?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            return false;
        }
        finally
        {
            if (cancel == run)
            {
                cancel = null;
                IsGenerating = false;
            }
            run.Dispose();
        }
    }

    private void Prepare(GridGenerator source)
    {
        if (grid != null) grid.Generated -= Clear;
        grid = source;
        grid.Generated += Clear; // a new map makes the old objects invalid
        width = grid.Width;
        height = grid.Height;
        idAt = new int[width * height];
        for (int i = 0; i < idAt.Length; i++) idAt[i] = -1;
    }

    private NatureBody Add(NatureEntry data, Vector2Int cell, float growth)
    {
        var body = new NatureBody(this, bodies.Count, data, cell, grid.CellToWorld(cell), grid.CellSize, growth);
        bodies.Add(body);
        idAt[cell.y * width + cell.x] = body.Id;
        Count++;
        grid.SetBlocked(cell, true);
        ChunkManager.Instance?.Register(body);
        return body;
    }

    public void Clear()
    {
        cancel?.Cancel();
        // Indexed loop: Remove() writes back into the list.
        for (int i = 0; i < bodies.Count; i++) bodies[i]?.Remove();
        bodies.Clear();
        idAt = null;
        Count = 0;
        growthTimer = 0f;
    }

    private void OnDestroy()
    {
        if (grid != null) grid.Generated -= Clear;
        Clear();
    }
    #endregion

    #region Interaction
    public bool TryGet(int id, out NatureBody body)
    {
        body = id >= 0 && id < bodies.Count ? bodies[id] : null;
        return body != null;
    }

    // -1 when the cell is empty or outside the map.
    public int IdAt(Vector2Int cell) =>
        idAt != null && cell.x >= 0 && cell.y >= 0 && cell.x < width && cell.y < height
            ? idAt[cell.y * width + cell.x] : -1;

    public bool HasNature(Vector2Int cell) => IdAt(cell) >= 0;
    public bool TryGetAt(Vector2Int cell, out NatureBody body) => TryGet(IdAt(cell), out body);

    public bool TryGetAt(Vector2 world, out NatureBody body)
    {
        body = null;
        return grid != null && TryGetAt(grid.WorldToCell(world), out body);
    }

    // Places one object by hand. Fails on blocked or occupied cells.
    public bool TrySpawn(NatureEntry data, Vector2Int cell, out NatureBody body)
    {
        body = null;
        if (data == null || data.Prefab == null || grid == null || idAt == null) return false;
        if (!grid.IsWalkable(cell.x, cell.y) || HasNature(cell)) return false;
        body = Add(data, cell, UnityEngine.Random.Range(MinStartGrowth, MaxStartGrowth));
        return true;
    }

    public bool TryDestroy(int id) => TryGet(id, out NatureBody body) && body.TryDestroy();
    public bool Remove(int id) => TryGet(id, out NatureBody body) && body.Remove();

    // Nearest object within 'radius' game units.
    public bool TryFindNearest(Vector2 from, float radius, out NatureBody nearest)
    {
        nearest = null;
        if (grid == null || idAt == null) return false;

        Vector2Int min = grid.WorldToCell(from - Vector2.one * radius);
        Vector2Int max = grid.WorldToCell(from + Vector2.one * radius);
        float best = radius * radius;

        for (int y = min.y; y <= max.y; y++)
            for (int x = min.x; x <= max.x; x++)
            {
                if (!TryGetAt(new Vector2Int(x, y), out NatureBody body)) continue;
                float distance = (body.Position - from).sqrMagnitude;
                if (distance > best) continue;
                best = distance;
                nearest = body;
            }
        return nearest != null;
    }

    // Called by NatureBody.Remove.
    internal void Release(NatureBody body)
    {
        bodies[body.Id] = null; // ids of other objects never change
        if (idAt != null) idAt[body.Cell.y * width + body.Cell.x] = -1;
        Count--;
        if (grid != null) grid.SetBlocked(body.Cell, false);
        Removed?.Invoke(body);
    }
    #endregion
}