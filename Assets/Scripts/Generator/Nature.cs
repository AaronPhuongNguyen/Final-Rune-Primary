using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Random = Unity.Mathematics.Random;

// Data exists for the whole map. Sprites exist only around the camera.
public class NatureGenerator : MonoBehaviour, ILateTick
{
    #region Inspector
    [SerializeField] private Nature_Settings nature = new Nature_Settings();
    [SerializeField] private NatureView_Settings view = new NatureView_Settings();
    [Tooltip("Empty = Camera.main. Should be orthographic.")]
    [SerializeField] private Camera viewCamera;
    #endregion

    public sealed class Item
    {
        public NatureObject Data;
        public Vector2 Offset; // position inside the cell, 0..1
        public float Scale;    // fraction of a cell
        public int Entry, Variant;
        internal SpriteRenderer View;
    }

    public event Action Generated;
    public event Action<NatureObject, Vector2> ObjectDestroyed;
    public int Count => items.Count;

    private Dictionary<int, Item> items = new Dictionary<int, Item>();
    private Dictionary<int, List<int>> chunks = new Dictionary<int, List<int>>(); // chunk -> cells
    private readonly Dictionary<int, List<int>> shown = new Dictionary<int, List<int>>();
    private readonly Stack<SpriteRenderer> pool = new Stack<SpriteRenderer>();
    private readonly List<int> stale = new List<int>();
    private Sprite[] fallback;
    private GridGenerator grid;
    private int width, height, chunkSize, columns;
    private CancellationTokenSource cancel;

    #region Generation
    // Call after the grid is ready. A new call replaces the old nature.
    public async Task<bool> GenerateAsync(GridGenerator source)
    {
        if (source == null || !source.IsReady) return false;

        Clear();
        var mine = cancel = new CancellationTokenSource();
        CancellationToken token = mine.Token;

        TerrainType[] cells = source.CopyCells();
        int w = source.Width, h = source.Height, size = view.ChunkSize;
        uint seed = source.Seed;
        Nature_Settings.Entry[] entries = (Nature_Settings.Entry[])nature.Entries.Clone();
        float clumpScale = nature.ClumpScale, jitter = nature.SizeJitter;

        try
        {
            var result = await Task.Run(
                () => Plan(cells, w, h, size, seed, entries, clumpScale, jitter, token), token);
            if (this == null || token.IsCancellationRequested) return false;

            grid = source;
            width = w;
            height = h;
            chunkSize = size;
            columns = (w + size - 1) / size;
            items = result.items;
            chunks = result.chunks;
            EnsureSprites();

            Debug.Log($"Nature: {items.Count} objects", this);
            Generated?.Invoke();
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            return false;
        }
    }

    public void Clear()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        cancel = null;

        stale.Clear();
        stale.AddRange(shown.Keys);
        foreach (int chunk in stale) Hide(chunk);
        items.Clear();
        chunks.Clear();
        grid = null;
    }

    private static (Dictionary<int, Item> items, Dictionary<int, List<int>> chunks) Plan(
        TerrainType[] cells, int width, int height, int chunkSize, uint seed,
        Nature_Settings.Entry[] entries, float clumpScale, float jitter, CancellationToken token)
    {
        var items = new Dictionary<int, Item>();
        var chunks = new Dictionary<int, List<int>>();
        int columns = (width + chunkSize - 1) / chunkSize;

        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int cell = y * width + x;
                int terrain = 1 << (int)cells[cell];
                // Each cell has its own random stream: same seed, same result.
                var random = new Random(math.hash(new uint3((uint)x, (uint)y, seed)) | 1u);

                for (int e = 0; e < entries.Length; e++)
                {
                    Nature_Settings.Entry entry = entries[e];
                    if (((int)entry.Terrain & terrain) == 0) continue;

                    float clump = math.saturate(noise.snoise(
                        new float2(x, y) / clumpScale + (seed % 1000u) + e * 37.1f) * 2f);
                    float chance = entry.Density * math.lerp(1f, clump * 2.5f, entry.Clumping);
                    if (random.NextFloat() >= chance) continue;

                    float scale = math.clamp(entry.Size * (1f + random.NextFloat(-jitter, jitter)), 0.05f, 1f);
                    // The whole object stays inside its cell.
                    float2 offset = scale * 0.5f + random.NextFloat2() * (1f - scale);

                    NatureObject data = NatureObject.Create(entry.Kind);
                    data.Setup(entry.MaxHealth, entry.Hardness);
                    items.Add(cell, new Item
                    {
                        Data = data,
                        Offset = new Vector2(offset.x, offset.y),
                        Scale = scale,
                        Entry = e,
                        Variant = random.NextInt(0, 1024)
                    });

                    int chunk = y / chunkSize * columns + x / chunkSize;
                    if (!chunks.TryGetValue(chunk, out List<int> list)) chunks[chunk] = list = new List<int>();
                    list.Add(cell);
                    break;
                }
            }
        }
        return (items, chunks);
    }
    #endregion

    #region Queries and damage
    public bool TryGet(Vector2 world, out Item item)
    {
        item = null;
        if (grid == null) return false;
        Vector2Int c = grid.WorldToCell(world);
        return grid.InBounds(c.x, c.y) && items.TryGetValue(c.y * width + c.x, out item);
    }

    // Terrain and nature combined. Use this for movement.
    public bool IsWalkable(Vector2 world)
        => grid != null && grid.GetCell(world).Walkable
        && !(TryGet(world, out Item item) && item.Data.BlocksMovement);

    // Damages the object in that cell. Removes it when destroyed.
    public float Damage(Vector2 world, float amount, int toolTier)
    {
        if (!TryGet(world, out Item item)) return 0f;

        float dealt = item.Data.Damage(amount, toolTier);
        if (item.Data.IsDestroyed)
        {
            Vector2Int c = grid.WorldToCell(world);
            Remove(c.y * width + c.x, item);
            ObjectDestroyed?.Invoke(item.Data, world);
        }
        return dealt;
    }

    private void Remove(int cell, Item item)
    {
        Release(item);
        items.Remove(cell);
        int chunk = cell / width / chunkSize * columns + cell % width / chunkSize;
        if (chunks.TryGetValue(chunk, out List<int> list)) list.Remove(cell);
    }
    #endregion

    #region Views
    private void OnEnable() => TickManager.AddTick(this);
    private void OnDisable() => TickManager.RemoveTick(this);

    public void LateTick(float dt)
    {
        if (grid == null) return;
        Camera cam = viewCamera != null ? viewCamera : Camera.main;
        if (cam == null) return;

        float halfHeight = cam.orthographicSize, halfWidth = halfHeight * cam.aspect;
        Vector2 centre = cam.transform.position;
        Vector2Int min = grid.WorldToCell(centre - new Vector2(halfWidth, halfHeight));
        Vector2Int max = grid.WorldToCell(centre + new Vector2(halfWidth, halfHeight));
        Vector2Int mid = grid.WorldToCell(centre);

        int rows = (height + chunkSize - 1) / chunkSize, half = view.MaxChunksPerAxis / 2;
        int midX = Mathf.FloorToInt(mid.x / (float)chunkSize), midY = Mathf.FloorToInt(mid.y / (float)chunkSize);
        int left = Mathf.Max(0, Mathf.Max(midX - half, min.x / chunkSize - view.Margin));
        int right = Mathf.Min(columns - 1, Mathf.Min(midX + half, max.x / chunkSize + view.Margin));
        int bottom = Mathf.Max(0, Mathf.Max(midY - half, min.y / chunkSize - view.Margin));
        int top = Mathf.Min(rows - 1, Mathf.Min(midY + half, max.y / chunkSize + view.Margin));

        stale.Clear();
        foreach (int chunk in shown.Keys)
        {
            int x = chunk % columns, y = chunk / columns;
            if (x < left || x > right || y < bottom || y > top) stale.Add(chunk);
        }
        foreach (int chunk in stale) Hide(chunk);

        long start = Stopwatch.GetTimestamp();
        long budget = (long)(view.FrameBudgetMs * Stopwatch.Frequency / 1000f);
        for (int y = bottom; y <= top; y++)
            for (int x = left; x <= right; x++)
            {
                int chunk = y * columns + x;
                if (shown.ContainsKey(chunk) || !chunks.TryGetValue(chunk, out List<int> list)) continue;
                Show(chunk, list);
                if (Stopwatch.GetTimestamp() - start >= budget) return; // rest next frame
            }
    }

    private void Show(int chunk, List<int> cells)
    {
        foreach (int cell in cells)
        {
            Item item = items[cell];
            Nature_Settings.Entry entry = nature.Entries[item.Entry];
            bool custom = entry.Sprites != null && entry.Sprites.Length > 0
                && entry.Sprites[item.Variant % entry.Sprites.Length] != null;
            Sprite sprite = custom ? entry.Sprites[item.Variant % entry.Sprites.Length] : fallback[item.Entry];

            SpriteRenderer renderer = pool.Count > 0 ? pool.Pop() : CreateRenderer();
            renderer.sprite = sprite;
            renderer.color = custom ? Color.white : entry.Color;

            // Fit any sprite size into the cell, whatever its pivot.
            Bounds b = sprite.bounds;
            float scale = item.Scale * grid.CellSize / Mathf.Max(b.size.x, b.size.y);
            Vector2 position = grid.CellToWorld(cell % width, cell / width)
                + (item.Offset - Vector2.one * 0.5f) * grid.CellSize;
            renderer.transform.localScale = new Vector3(scale, scale, 1f);
            renderer.transform.position = position - (Vector2)b.center * scale;
            if (renderer.TryGetComponent(out ShadowCaster shadow))
                shadow.enabled = item.Data.Kind != NatureKind.Grass;
            renderer.gameObject.SetActive(true);
            item.View = renderer;
        }
        shown[chunk] = new List<int>(cells);
    }

    private void Hide(int chunk)
    {
        foreach (int cell in shown[chunk])
            if (items.TryGetValue(cell, out Item item)) Release(item);
        shown.Remove(chunk);
    }

    private void Release(Item item)
    {
        if (item.View == null) return;
        item.View.gameObject.SetActive(false);
        pool.Push(item.View);
        item.View = null;
    }

    private SpriteRenderer CreateRenderer()
    {
        var child = new GameObject("Nature");
        child.transform.SetParent(transform, false);
        var renderer = child.AddComponent<SpriteRenderer>();
        renderer.sortingOrder = nature.SortingOrder;
        child.SetActive(false); // the shadow registers once the sprite is placed
        child.AddComponent<ShadowCaster>();
        return renderer;
    }

    // White shapes, tinted by the entry colour.
    private void EnsureSprites()
    {
        if (fallback != null && fallback.Length == nature.Entries.Length) return;
        DestroySprites();

        const int size = 16;
        fallback = new Sprite[nature.Entries.Length];
        for (int e = 0; e < fallback.Length; e++)
        {
            NatureKind kind = nature.Entries[e].Kind;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    bool fill =
                        kind == NatureKind.Grass ? x % 3 == 1 && y < 6 + x * 7 % 9 :
                        kind == NatureKind.Stone ? Mathf.Abs(dx) + Mathf.Abs(dy) * 1.3f < 1.3f :
                        kind == NatureKind.IronOre ? Mathf.Abs(dx) + Mathf.Abs(dy) < 1f :
                        dx * dx + dy * dy < 1f;
                    texture.SetPixel(x, y, fill ? Color.white : Color.clear);
                }
            texture.Apply();
            fallback[e] = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }
    }

    private void DestroySprites()
    {
        if (fallback == null) return;
        foreach (Sprite sprite in fallback)
        {
            if (sprite == null) continue;
            Destroy(sprite.texture);
            Destroy(sprite);
        }
        fallback = null;
    }

    private void OnDestroy()
    {
        cancel?.Cancel();
        DestroySprites();
    }
    #endregion
}