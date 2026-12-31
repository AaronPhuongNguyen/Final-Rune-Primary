using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

public class GridGenerator : MonoBehaviour
{
    #region Inspector
    [SerializeField] private Map_Settings map = new Map_Settings();
    [SerializeField] private Noise_Settings noise = new Noise_Settings();
    [SerializeField] private Coast_Settings coast = new Coast_Settings();
    [SerializeField] private River_Settings river = new River_Settings();
    [SerializeField] private Terrain_Settings terrain = new Terrain_Settings();
    [SerializeField] private Gizmo_Settings gizmo = new Gizmo_Settings();
    #endregion

    public event Action Generated;
    // Number of times GenerateAsync invokes step: about a quarter to a third of the world's total.
    public static int StepCount(int width, int height) => Math.Max(30, width * height / 2048);
    private static double secondsPerCell = 1e-6; // refined after every build
    public bool IsGenerating { get; private set; }
    public bool IsReady => data != null;
    // Current map snapshot, safe to use from any thread. Null before the first generation.
    public GridData Data => data;
    // Size the next generation will use.
    public int TargetWidth => Mathf.Clamp(map.Width, Map_Settings.MinSize, Map_Settings.MaxSize);
    public int TargetHeight => Mathf.Clamp(map.Height, Map_Settings.MinSize, Map_Settings.MaxSize);
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint Seed => map.Seed;
    public float CellSize => cellSize;
    public Vector2 Origin => origin;
    public Color ColorOf(TerrainType type) => terrain.Get(type).Color;
    // A snapshot that background threads can read safely.
    public TerrainType[] CopyCells() => data?.CopyCells();

    private GridData data;
    private float cellSize = 1f;
    private Vector2 origin; // bottom-left corner, so the map is centred on (0,0)
    private CancellationTokenSource cancel;
    private readonly Mesh[] preview = new Mesh[Enum.GetValues(typeof(TerrainType)).Length];

    #region Unity
#if UNITY_EDITOR
    // Apply terrain rules edited in the Inspector during Play mode.
    private void OnValidate() => RefreshRules();
#endif

    private void OnDestroy()
    {
        cancel?.Cancel();
        ClearPreview();
    }
    #endregion

    #region Generation
    [ContextMenu("Generate")]
    private async void GenerateFromMenu() => await GenerateAsync();

    // Call from the main thread. A new call cancels the running one.
    // step is invoked StepCount(width, height) times as the work advances.
    public async Task<bool> GenerateAsync(Action step = null, CancellationToken token = default)
    {
        cancel?.Cancel();
        var source = cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        IsGenerating = true;

        try
        {
            if (map.RandomSeed) map.Seed = unchecked((uint)Stopwatch.GetTimestamp());
            if (map.Seed == 0) map.Seed = 1;
            RNG.SetSeed(map.Seed);
            uint buildSeed = (uint)RNG.GetInt(1, int.MaxValue);

            int width = Mathf.Clamp(map.Width, Map_Settings.MinSize, Map_Settings.MaxSize);
            int height = Mathf.Clamp(map.Height, Map_Settings.MinSize, Map_Settings.MaxSize);

            long started = Stopwatch.GetTimestamp();
            var builder = new MapBuilder(width, height, buildSeed, noise, coast, river, source.Token);
            float size = map.CellSize;
            Vector2 corner = new Vector2(width, height) * (-0.5f * size);
            // Region labelling runs in the background too.
            Task<GridData> build = Task.Run(
                () => new GridData(builder.Build(), width, height, size, corner, terrain), source.Token);

            // The build can't say how far it is, so the bar follows an estimate until it finishes.
            int buildSteps = StepCount(width, height) - 2, sent = 0; // 2 left for preview and apply
            if (step != null)
            {
                double expected = Math.Max(0.05, width * (double)height * secondsPerCell);
                while (!build.IsCompleted)
                {
                    double elapsed = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
                    int due = Math.Max(1, (int)(buildSteps * 0.95 * (1.0 - Math.Exp(-2.0 * elapsed / expected))));
                    for (; sent < due; sent++) step();
                    await Task.Yield();
                    if (this == null || source.IsCancellationRequested) return false;
                }
            }
            GridData result = await build;
            secondsPerCell = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency / (width * (double)height);

            if (this == null || source.IsCancellationRequested) return false;
            for (; sent < buildSteps; sent++) step?.Invoke();

#if UNITY_EDITOR
            int resolution = gizmo.Resolution;
            var quads = await Task.Run(() => PlanPreview(result, resolution), source.Token);
            if (this == null || source.IsCancellationRequested) return false;
#endif
            step?.Invoke();
            await Task.Yield(); // mesh upload gets its own frame
            if (this == null || source.IsCancellationRequested) return false;

            Width = width;
            Height = height;
            cellSize = size;
            origin = corner;
            data = result;
#if UNITY_EDITOR
            BuildPreview(quads); // gizmos only exist in the editor
#endif

            double seconds = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
            Debug.Log($"Grid {width}x{height}, seed {map.Seed}, {seconds * 1000.0:F0} ms", this);

            step?.Invoke();
            Generated?.Invoke();
            return true;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Debug.LogException(e, this); }
        finally
        {
            if (cancel == source)
            {
                cancel = null;
                IsGenerating = false;
            }
            source.Dispose();
        }
        return false;
    }
    #endregion

    #region Queries
    public bool InBounds(int x, int y) => data != null && data.InBounds(x, y);
    private readonly HashSet<Vector2Int> blocked = new HashSet<Vector2Int>(); // cells taken by objects

    public void SetBlocked(Vector2Int cell, bool value)
    {
        if (value) blocked.Add(cell);
        else blocked.Remove(cell);
    }

    public bool IsWalkable(int x, int y) =>
        data != null && data.IsWalkable(x, y) && !blocked.Contains(new Vector2Int(x, y));
    public bool IsWalkable(Vector2 world) { Vector2Int c = WorldToCell(world); return IsWalkable(c.x, c.y); }

    public Vector2Int WorldToCell(Vector2 world)
    {
        Vector2 local = (world - origin) / cellSize;
        return new Vector2Int(Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y));
    }

    // Centre of the cell.
    public Vector2 CellToWorld(int x, int y) => origin + new Vector2(x + 0.5f, y + 0.5f) * cellSize;
    public Vector2 CellToWorld(Vector2Int cell) => CellToWorld(cell.x, cell.y);

    // Outside the map counts as blocked deep water.
    public GridCell GetCell(int x, int y) =>
        data != null ? data.GetCell(x, y) : new GridCell(TerrainType.DeepWater, false, terrain.DeepWater.SpeedPenalty);
    public GridCell GetCell(Vector2Int cell) => GetCell(cell.x, cell.y);
    public GridCell GetCell(Vector2 world) => GetCell(WorldToCell(world));

    // Call after changing terrain rules from code.
    public void RefreshRules()
    {
        if (data != null) data = data.WithRules(terrain);
    }
    #endregion

    #region Pathfinding
    public PathResult FindPath(Vector2 from, Vector2 to, PathMode mode = PathMode.Smart) =>
        data != null ? data.FindPath(from, to, mode) : new PathResult { Mode = mode };

    public PathResult FindPath(Vector2Int from, Vector2Int to, PathMode mode = PathMode.Smart) =>
        FindPath(CellToWorld(from), CellToWorld(to), mode);

    public PathResult FindPath(Transform from, Transform to, PathMode mode = PathMode.Smart) =>
        FindPath((Vector2)from.position, (Vector2)to.position, mode);

    // Runs on a background thread. Use for long routes or many pawns.
    public Task<PathResult> FindPathAsync(Vector2 from, Vector2 to, PathMode mode = PathMode.Smart,
                                          CancellationToken token = default)
    {
        GridData snapshot = data;
        if (snapshot == null) return Task.FromResult(new PathResult { Mode = mode });
        return Task.Run(() => snapshot.FindPath(from, to, mode, token), token);
    }

    public bool HasLineOfSight(Vector2 from, Vector2 to) => data != null && data.HasLineOfSight(from, to);
    #endregion

    #region Compare and shapes
    // These return null before the first generation.
    public NeighborReport CompareGrid(Vector2Int cell, int range = 3, NeighborReport reuse = null) =>
        data?.CompareArea(cell, range, reuse);
    public NeighborReport CompareGrid(Vector2 world, int range = 3, NeighborReport reuse = null) =>
        CompareGrid(WorldToCell(world), range, reuse);

    public CellComparison? CompareCells(Vector2 a, Vector2 b) => data?.Compare(WorldToCell(a), WorldToCell(b));

    public ShapeResult CastCircle(Vector2 center, float radius, ShapeResult reuse = null) =>
        data?.Cast(GridShape.Circle, center, radius, reuse);

    // size = full side length in game units.
    public ShapeResult CastSquare(Vector2 center, float size, ShapeResult reuse = null) =>
        data?.Cast(GridShape.Square, center, size * 0.5f, reuse);
    #endregion

    #region Gizmos
    // Runs on a background thread. Equal neighbours in a row become one rectangle.
    private static List<(TerrainType type, RectInt area)> PlanPreview(GridData map, int resolution)
    {
        int width = map.Width, height = map.Height;
        int step = Math.Max(1, (int)Math.Ceiling(Math.Max(width, height) / (double)Math.Max(1, resolution)));
        TerrainType[] cells = map.CopyCells();
        var quads = new List<(TerrainType, RectInt)>();

        for (int y = 0; y < height; y += step)
        {
            int top = Math.Min(height, y + step), start = 0;
            TerrainType run = Sample(cells, width, 0, y, Math.Min(width, step), top);

            for (int x = step; ; x += step)
            {
                bool end = x >= width;
                TerrainType next = end ? run : Sample(cells, width, x, y, Math.Min(width, x + step), top);
                if (!end && next == run) continue;

                quads.Add((run, new RectInt(start, y, Math.Min(x, width) - start, top - y)));
                if (end) break;
                start = x;
                run = next;
            }
        }
        return quads;
    }

    // One mesh per terrain type.
    private void BuildPreview(List<(TerrainType type, RectInt area)> quads)
    {
        ClearPreview();
        var vertices = new List<Vector3>[preview.Length];
        var triangles = new List<int>[preview.Length];
        for (int i = 0; i < preview.Length; i++)
        {
            vertices[i] = new List<Vector3>();
            triangles[i] = new List<int>();
        }

        foreach ((TerrainType type, RectInt area) in quads)
        {
            Vector3 min = origin + new Vector2(area.xMin, area.yMin) * cellSize;
            Vector3 max = origin + new Vector2(area.xMax, area.yMax) * cellSize;
            List<Vector3> v = vertices[(int)type];
            int first = v.Count;
            v.Add(min);
            v.Add(new Vector3(min.x, max.y));
            v.Add(max);
            v.Add(new Vector3(max.x, min.y));

            List<int> t = triangles[(int)type];
            t.Add(first); t.Add(first + 1); t.Add(first + 2);
            t.Add(first); t.Add(first + 2); t.Add(first + 3);
        }

        for (int i = 0; i < preview.Length; i++)
        {
            if (vertices[i].Count == 0) continue;
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices[i]);
            mesh.SetTriangles(triangles[i], 0);
            var normals = new Vector3[vertices[i].Count]; // flat map: all face the camera
            for (int n = 0; n < normals.Length; n++) normals[n] = Vector3.back;
            mesh.normals = normals;
            preview[i] = mesh;
        }
    }

    // Keeps thin rivers visible when several cells share one preview square.
    private static TerrainType Sample(TerrainType[] cells, int width, int x, int y, int right, int top)
    {
        for (int j = y; j < top; j++)
            for (int i = x; i < right; i++)
                if (cells[j * width + i] == TerrainType.River) return TerrainType.River;
        return cells[y * width + x];
    }

    private void ClearPreview()
    {
        for (int i = 0; i < preview.Length; i++)
        {
            if (preview[i] == null) continue;
            if (Application.isPlaying) Destroy(preview[i]);
            else DestroyImmediate(preview[i]);
            preview[i] = null;
        }
    }

    private void OnDrawGizmos()
    {
        if (!gizmo.Show) return;

        for (int i = 0; i < preview.Length; i++)
        {
            if (preview[i] == null) continue;
            Gizmos.color = terrain.Get((TerrainType)i).Color;
            Gizmos.DrawMesh(preview[i]);
        }

        Gizmos.color = Color.white;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(map.Width, map.Height) * map.CellSize);
    }
    #endregion
}