using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Tilemaps;
using Debug = UnityEngine.Debug;

public enum TileResolution { Low = 16, Medium = 32, High = 64, Ultra = 128 }

// How terrain types blend into each other.
public enum EdgeStyle { None, Crisp, Soft, Grainy }

public class TerrainGenerator : MonoBehaviour
{
    #region Inspector
    [Tooltip("Pixels per tile. Higher is sharper and uses more memory.")]
    [SerializeField] private TileResolution resolution = TileResolution.Medium;
    [SerializeField] private EdgeStyle edges = EdgeStyle.Soft;
    [SerializeField] private int sortingOrder = -100;
    [Tooltip("Optional. Empty = all tiles are generated from the terrain colours.")]
    [SerializeField] private TileDatabase database;
    #endregion

    public event Action Generated;
    public bool IsGenerating { get; private set; }
    public float Progress { get; private set; }

    private const int TileSteps = 10;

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

    private const int ChunkSize = 32; // small chunks keep each frame short
    private const float FrameBudgetMs = 6f;

    private UnityEngine.Grid root;
    private Tilemap baseMap;
    private readonly Tilemap[] edgeMaps = new Tilemap[8];
    private TileFactory factory;
    private CancellationTokenSource cancel;

    #region Init
    // Number of times GenerateAsync invokes step for a map of this size.
    public static int StepCount(int width, int height) =>
        1 + TileSteps + ((width + ChunkSize - 1) / ChunkSize) * ((height + ChunkSize - 1) / ChunkSize);

    // Call from the main thread. True when every tile is placed.
    public async Task<bool> GenerateAsync(GridGenerator grid, Action step = null, CancellationToken external = default)
    {
        if (grid == null || !grid.IsReady)
        {
            Debug.LogWarning("TerrainGenerator needs a generated GridGenerator.", this);
            return false;
        }

        cancel?.Cancel();
        var source = cancel = CancellationTokenSource.CreateLinkedTokenSource(external);
        var token = source.Token;
        IsGenerating = true;
        Progress = 0f;

        try
        {
            EnsureTilemaps(grid);
            ClearMaps();
            factory?.Dispose();
            factory = new TileFactory(grid, (int)resolution, edges, database);

            TerrainType[] cells = grid.CopyCells();
            int width = grid.Width, height = grid.Height;
            uint seed = grid.Seed;
            bool blending = edges != EdgeStyle.None;

            long started = Stopwatch.GetTimestamp();
            Chunk[] chunks = await Task.Run(
                () => Plan(cells, width, height, seed, blending, token), token);
            if (this == null || token.IsCancellationRequested) return false;

            step?.Invoke();

            long budget = (long)(FrameBudgetMs * Stopwatch.Frequency / 1000f);
            long frameStart = Stopwatch.GetTimestamp();

            // Waits for the next frame once this one has used its budget. False = stop.
            async Task<bool> Pace()
            {
                if (Stopwatch.GetTimestamp() - frameStart < budget) return true;
                factory.Apply();
                await Task.Yield();
                if (this == null || token.IsCancellationRequested) return false;
                frameStart = Stopwatch.GetTimestamp();
                return true;
            }

            // 1. Create the tiles first, so placing never has to paint many at once.
            var types = new HashSet<TerrainType>(cells);
            var keys = new HashSet<int>();
            foreach (Chunk chunk in chunks)
                foreach (var edge in chunk.Edges) keys.Add(edge.key);

            int total = types.Count + keys.Count, done = 0, reported = 0;

            void Advance()
            {
                done++;
                while (reported < done * TileSteps / total)
                {
                    reported++;
                    step?.Invoke();
                }
            }

            foreach (TerrainType type in types)
            {
                factory.Base(type, 0);
                Advance();
                if (!await Pace()) return false;
            }
            foreach (int key in keys)
            {
                factory.Edge(key);
                Advance();
                if (!await Pace()) return false;
            }

            // 2. Place them.
            for (int i = 0; i < chunks.Length; i++)
            {
                Place(chunks[i], cells, width);
                Progress = (i + 1f) / chunks.Length;
                step?.Invoke();
                if (!await Pace()) return false;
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
        bool blending, CancellationToken token)
    {
        const int size = ChunkSize;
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

        baseMap = EnsureMap("Base", sortingOrder);
        for (int i = 0; i < Order.Length; i++)
            edgeMaps[(int)Order[i]] = EnsureMap("Edge " + Order[i], sortingOrder + 1 + i);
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