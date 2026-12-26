using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Tilemaps;
using Debug = UnityEngine.Debug;

public class TerrainGenerator : MonoBehaviour
{
    #region Inspector
    [Tooltip("Empty = created as a child.")]
    [SerializeField] private UnityEngine.Grid root;
    [SerializeField] private Tile_Settings tiles = new Tile_Settings();
    [SerializeField] private Blend_Settings blend = new Blend_Settings();
    [SerializeField] private Loading_Settings loading = new Loading_Settings();
    #endregion

    public event Action Generated;
    public bool IsGenerating { get; private set; }
    public float Progress { get; private set; }

    // Draw order, lowest first. Higher terrain spreads its solid edge over lower.
    private static readonly TerrainType[] Order =
    {
        TerrainType.DeepWater, TerrainType.Water, TerrainType.River, TerrainType.Mud,
        TerrainType.Sand, TerrainType.Plain, TerrainType.Mountain, TerrainType.Peak
    };
    private static readonly int[] Priority = BuildPriority();
    private static readonly int2[] Offsets =
    {
        new int2(0, 1), new int2(1, 1), new int2(1, 0), new int2(1, -1),
        new int2(0, -1), new int2(-1, -1), new int2(-1, 0), new int2(-1, 1)
    };

    private sealed class Chunk
    {
        public BoundsInt Bounds;
        public byte[] Variants;
        public readonly List<(Vector3Int cell, int key)> Edges = new List<(Vector3Int, int)>();
    }

    private Tilemap baseMap;
    private readonly Tilemap[] edgeMaps = new Tilemap[8];
    private TileFactory factory;
    private CancellationTokenSource cancel;

    #region Init
    [ContextMenu("Generate")]
    public async void Generate() => await GenerateAsync();

    // True when every tile is placed.
    public async Task<bool> GenerateAsync()
    {
        GridGenerator grid = GetComponentInParent<GridGenerator>();
        if (grid == null || !grid.IsReady)
        {
            Debug.LogWarning("TerrainGenerator needs a generated GridGenerator on a parent.", this);
            return false;
        }

        cancel?.Cancel();
        var source = cancel = new CancellationTokenSource();
        var token = source.Token;
        IsGenerating = true;
        Progress = 0f;

        try
        {
            EnsureTilemaps(grid);
            ClearMaps();
            factory?.Dispose();
            factory = new TileFactory(grid, tiles, blend);

            TerrainType[] cells = grid.CopyCells();
            int width = grid.Width, height = grid.Height;
            uint seed = grid.Seed;
            int chunkSize = loading.ChunkSize, variants = tiles.Variants;
            bool blending = blend.Enabled;

            long started = Stopwatch.GetTimestamp();
            Chunk[] chunks = await Task.Run(
                () => Plan(cells, width, height, seed, chunkSize, variants, blending, token), token);
            if (this == null || token.IsCancellationRequested) return false;

            long budget = (long)(loading.FrameBudgetMs * Stopwatch.Frequency / 1000f);
            long frameStart = Stopwatch.GetTimestamp();

            for (int i = 0; i < chunks.Length; i++)
            {
                Place(chunks[i], cells, width);
                Progress = (i + 1f) / chunks.Length;

                if (Stopwatch.GetTimestamp() - frameStart < budget) continue;
                factory.Apply();
                await Task.Yield(); // continue next frame
                if (this == null || token.IsCancellationRequested) return false;
                frameStart = Stopwatch.GetTimestamp();
            }
            factory.Apply();

            double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            Debug.Log($"Terrain tiles placed in {ms:F0} ms", this);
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

    private void OnDestroy()
    {
        cancel?.Cancel();
        factory?.Dispose();
    }
    #endregion

    #region Planning (background threads)
    private static Chunk[] Plan(TerrainType[] cells, int width, int height, uint seed,
        int size, int variants, bool blending, CancellationToken token)
    {
        int columns = (width + size - 1) / size, rows = (height + size - 1) / size;
        var chunks = new Chunk[columns * rows];

        Parallel.For(0, chunks.Length, new ParallelOptions { CancellationToken = token }, index =>
        {
            int startX = index % columns * size, startY = index / columns * size;
            int w = Math.Min(size, width - startX), h = Math.Min(size, height - startY);
            var chunk = new Chunk
            {
                Bounds = new BoundsInt(startX, startY, 0, w, h, 1),
                Variants = new byte[w * h]
            };
            var masks = new int[8];

            for (int y = startY; y < startY + h; y++)
                for (int x = startX; x < startX + w; x++)
                {
                    uint hash = math.hash(new uint3((uint)x, (uint)y, seed));
                    chunk.Variants[(y - startY) * w + x - startX] = (byte)(hash & 255);
                    if (!blending) continue;

                    TerrainType own = cells[y * width + x];
                    Array.Clear(masks, 0, masks.Length);
                    for (int n = 0; n < 8; n++)
                    {
                        int nx = x + Offsets[n].x, ny = y + Offsets[n].y;
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        TerrainType other = cells[ny * width + nx];
                        if (other != own) masks[(int)other] |= 1 << n;
                    }

                    for (int t = 0; t < 8; t++)
                    {
                        int mask = Trim(masks[t]);
                        if (mask == 0) continue;
                        int key = TileFactory.Key((TerrainType)t, Priority[t] > Priority[(int)own],
                            (int)(hash >> 8) % 2 & 1, mask);
                        chunk.Edges.Add((new Vector3Int(x, y, 0), key));
                    }
                }
            chunks[index] = chunk;
        });
        return chunks;
    }

    // A corner only matters when neither side next to it is set (256 masks become 47).
    private static int Trim(int mask)
    {
        if ((mask & (TileFactory.N | TileFactory.E)) != 0) mask &= ~TileFactory.NE;
        if ((mask & (TileFactory.E | TileFactory.S)) != 0) mask &= ~TileFactory.SE;
        if ((mask & (TileFactory.S | TileFactory.W)) != 0) mask &= ~TileFactory.SW;
        if ((mask & (TileFactory.W | TileFactory.N)) != 0) mask &= ~TileFactory.NW;
        return mask;
    }

    private static int[] BuildPriority()
    {
        var priority = new int[Order.Length];
        for (int i = 0; i < Order.Length; i++) priority[(int)Order[i]] = i;
        return priority;
    }
    #endregion

    #region Tilemaps (main thread)
    private void Place(Chunk chunk, TerrainType[] cells, int width)
    {
        BoundsInt b = chunk.Bounds;
        var block = new TileBase[chunk.Variants.Length];
        for (int i = 0; i < block.Length; i++)
        {
            int x = b.xMin + i % b.size.x, y = b.yMin + i / b.size.x;
            block[i] = factory.Base(cells[y * width + x], chunk.Variants[i]);
        }
        baseMap.SetTilesBlock(b, block);

        var positions = new List<Vector3Int>[8];
        var placed = new List<TileBase>[8];
        foreach (var (cell, key) in chunk.Edges)
        {
            int type = key >> 11;
            if (positions[type] == null)
            {
                positions[type] = new List<Vector3Int>();
                placed[type] = new List<TileBase>();
            }
            positions[type].Add(cell);
            placed[type].Add(factory.Edge(key));
        }

        for (int t = 0; t < 8; t++)
            if (positions[t] != null) edgeMaps[t].SetTiles(positions[t].ToArray(), placed[t].ToArray());
    }

    private void EnsureTilemaps(GridGenerator grid)
    {
        if (root == null)
        {
            Transform found = transform.Find("TilemapRoot");
            GameObject holder = found != null ? found.gameObject : new GameObject("TilemapRoot");
            holder.transform.SetParent(transform, false);
            if (!holder.TryGetComponent(out root)) root = holder.AddComponent<UnityEngine.Grid>();
        }

        root.transform.SetPositionAndRotation(grid.Origin, Quaternion.identity);
        root.cellSize = new Vector3(grid.CellSize, grid.CellSize, 0f);

        baseMap = EnsureMap("Base", tiles.SortingOrder);
        for (int i = 0; i < Order.Length; i++)
            edgeMaps[(int)Order[i]] = EnsureMap("Edge " + Order[i], tiles.SortingOrder + 1 + i);
    }

    private Tilemap EnsureMap(string label, int order)
    {
        Transform child = root.transform.Find(label);
        if (child == null)
        {
            child = new GameObject(label).transform;
            child.SetParent(root.transform, false);
        }
        if (!child.TryGetComponent(out Tilemap tilemap)) tilemap = child.gameObject.AddComponent<Tilemap>();
        if (!child.TryGetComponent(out TilemapRenderer view)) view = child.gameObject.AddComponent<TilemapRenderer>();
        view.sortingOrder = order;
        return tilemap;
    }

    private void ClearMaps()
    {
        baseMap.ClearAllTiles();
        foreach (var tilemap in edgeMaps) tilemap.ClearAllTiles();
    }
    #endregion
}