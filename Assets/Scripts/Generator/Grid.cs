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
    public TerrainGenerator tg;
    [SerializeField] private bool generateOnStart = true;

    [SerializeField] private Map_Settings map = new Map_Settings();
    [SerializeField] private Noise_Settings noise = new Noise_Settings();
    [SerializeField] private Coast_Settings coast = new Coast_Settings();
    [SerializeField] private River_Settings river = new River_Settings();
    [SerializeField] private Terrain_Settings terrain = new Terrain_Settings();
    [SerializeField] private Gizmo_Settings gizmo = new Gizmo_Settings();
    #endregion

    public event Action Generated;
    public bool GenerateOnStart { get => generateOnStart; set => generateOnStart = value; }
    public bool IsGenerating { get; private set; }
    public bool IsReady => cells != null;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint Seed => map.Seed;
    public float CellSize => cellSize;
    public Vector2 Origin => origin;
    public Color ColorOf(TerrainType type) => terrain.Get(type).Color;
    // A snapshot that background threads can read safely.
    public TerrainType[] CopyCells() => cells == null ? null : (TerrainType[])cells.Clone();

    private TerrainType[] cells;
    private float cellSize = 1f;
    private Vector2 origin; // bottom-left corner, so the map is centred on (0,0)
    private CancellationTokenSource cancel;
    private readonly Mesh[] preview = new Mesh[Enum.GetValues(typeof(TerrainType)).Length];

    #region Unity
    private async void Start()
    {
        if (generateOnStart) await GenerateAsync();
    }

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
    public async Task<bool> GenerateAsync(bool callTerrain = true)
    {
        cancel?.Cancel();
        var source = cancel = new CancellationTokenSource();
        IsGenerating = true;

        try
        {
            EnsureTerrainGenerator();

            if (map.RandomSeed) map.Seed = unchecked((uint)Stopwatch.GetTimestamp());
            if (map.Seed == 0) map.Seed = 1;
            RNG.SetSeed(map.Seed);
            uint buildSeed = (uint)RNG.GetInt(1, int.MaxValue);

            int width = Mathf.Clamp(map.Width, Map_Settings.MinSize, Map_Settings.MaxSize);
            int height = Mathf.Clamp(map.Height, Map_Settings.MinSize, Map_Settings.MaxSize);

            long started = Stopwatch.GetTimestamp();
            var builder = new MapBuilder(width, height, buildSeed, noise, coast, river, source.Token);
            TerrainType[] result = await Task.Run(builder.Build, source.Token);

            // Back on the main thread. Drop the result if it is outdated.
            if (this == null || source.IsCancellationRequested) return false;

            Width = width;
            Height = height;
            cellSize = map.CellSize;
            origin = new Vector2(width, height) * (-0.5f * cellSize);
            cells = result;
            BuildPreview();

            double seconds = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
            Debug.Log($"Grid {width}x{height}, seed {map.Seed}, {seconds * 1000.0:F0} ms", this);

            if (callTerrain) tg.Generate();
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

    private void EnsureTerrainGenerator()
    {
        if (tg == null) tg = GetComponentInChildren<TerrainGenerator>();
        if (tg == null)
        {
            var child = new GameObject("TerrainGenerator");
            child.transform.SetParent(transform, false);
            tg = child.AddComponent<TerrainGenerator>();
        }
        else if (!tg.transform.IsChildOf(transform)) tg.transform.SetParent(transform, true);
    }
    #endregion

    #region Queries
    public bool InBounds(int x, int y) => cells != null && x >= 0 && y >= 0 && x < Width && y < Height;

    public Vector2Int WorldToCell(Vector2 world)
    {
        Vector2 local = (world - origin) / cellSize;
        return new Vector2Int(Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y));
    }

    // Centre of the cell.
    public Vector2 CellToWorld(int x, int y) => origin + new Vector2(x + 0.5f, y + 0.5f) * cellSize;

    // Outside the map counts as blocked deep water.
    public GridCell GetCell(int x, int y)
    {
        TerrainType type = InBounds(x, y) ? cells[y * Width + x] : TerrainType.DeepWater;
        Terrain_Settings.Rule rule = terrain.Get(type);
        return new GridCell(type, rule.Walkable, rule.SpeedPenalty);
    }

    public GridCell GetCell(Vector2 world)
    {
        Vector2Int c = WorldToCell(world);
        return GetCell(c.x, c.y);
    }
    #endregion

    #region Gizmos
    // One mesh per terrain type, so millions of cells don't mean millions of draw calls.
    private void BuildPreview()
    {
        ClearPreview();
        int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Width, Height) / (float)gizmo.Resolution));

        var vertices = new List<Vector3>[preview.Length];
        var triangles = new List<int>[preview.Length];
        for (int i = 0; i < preview.Length; i++)
        {
            vertices[i] = new List<Vector3>();
            triangles[i] = new List<int>();
        }

        for (int y = 0; y < Height; y += step)
            for (int x = 0; x < Width; x += step)
            {
                int right = Mathf.Min(Width, x + step), top = Mathf.Min(Height, y + step);
                int type = (int)Sample(x, y, right, top);

                Vector3 min = origin + new Vector2(x, y) * cellSize;
                Vector3 max = origin + new Vector2(right, top) * cellSize;
                List<Vector3> v = vertices[type];
                int first = v.Count;
                v.Add(min);
                v.Add(new Vector3(min.x, max.y));
                v.Add(max);
                v.Add(new Vector3(max.x, min.y));

                List<int> t = triangles[type];
                t.Add(first); t.Add(first + 1); t.Add(first + 2);
                t.Add(first); t.Add(first + 2); t.Add(first + 3);
            }

        for (int i = 0; i < preview.Length; i++)
        {
            if (vertices[i].Count == 0) continue;
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices[i]);
            mesh.SetTriangles(triangles[i], 0);
            mesh.RecalculateNormals();
            preview[i] = mesh;
        }
    }

    // Keeps thin rivers visible when several cells share one preview square.
    private TerrainType Sample(int x, int y, int right, int top)
    {
        for (int j = y; j < top; j++)
            for (int i = x; i < right; i++)
                if (cells[j * Width + i] == TerrainType.River) return TerrainType.River;
        return cells[y * Width + x];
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