using System.Collections.Generic;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Tilemaps;
using Random = Unity.Mathematics.Random;

// Draws base and edge tiles into one atlas, so the tilemaps batch well.
public sealed class TileFactory
{
    // Neighbour bits, clockwise from up.
    public const int N = 1, NE = 2, E = 4, SE = 8, S = 16, SW = 32, W = 64, NW = 128;

    private const int AtlasSize = 4096;

    private readonly int size;
    private readonly float ppu;
    private readonly uint seed;
    private readonly Tile_Settings tiles;
    private readonly Blend_Settings blend;
    private readonly GridGenerator grid;
    private readonly Texture2D atlas;
    private readonly List<Object> created = new List<Object>();
    private readonly Dictionary<int, Tile> edges = new Dictionary<int, Tile>();
    private readonly Dictionary<TerrainType, TileBase[]> bases = new Dictionary<TerrainType, TileBase[]>();
    private int slot;

    public TileFactory(GridGenerator grid, Tile_Settings tiles, Blend_Settings blend)
    {
        this.grid = grid;
        this.tiles = tiles;
        this.blend = blend;
        seed = grid.Seed == 0 ? 1u : grid.Seed;
        size = tiles.PixelsPerTile;
        ppu = size / grid.CellSize;
        atlas = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };
        created.Add(atlas);
    }

    public TileBase Base(TerrainType type, int variant)
    {
        if (!bases.TryGetValue(type, out TileBase[] set))
        {
            set = Custom(type);
            if (set == null)
            {
                set = new TileBase[tiles.Variants];
                for (int v = 0; v < set.Length; v++) set[v] = CreateTile(Paint(type, v));
            }
            bases[type] = set;
        }
        return set[variant % set.Length];
    }

    // Key layout: type | strong | variant | mask.
    public static int Key(TerrainType type, bool strong, int variant, int mask)
        => (int)type << 11 | (strong ? 1 : 0) << 10 | variant << 8 | mask;

    public Tile Edge(int key)
    {
        if (edges.TryGetValue(key, out Tile tile)) return tile;

        var type = (TerrainType)(key >> 11);
        bool strong = (key & 1 << 10) != 0;
        int variant = key >> 8 & 3, mask = key & 255;

        Color32[] pixels = Source(type, variant);
        var random = new Random(Unity.Mathematics.math.hash(new Unity.Mathematics.uint2(seed, (uint)key)) | 1u);

        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = DistanceToNeighbour((x + 0.5f) / size, (y + 0.5f) / size, mask);
                bool solid = strong && d < blend.EdgeWidth * random.NextFloat(0.4f, 1.6f);
                // Grains thin out the farther they fly. The weaker side throws fewer.
                float chance = blend.ScatterDensity * (strong ? 1f : 0.5f)
                    * Mathf.Clamp01(1f - d / blend.ScatterWidth);
                if (!solid && random.NextFloat() >= chance) pixels[y * size + x].a = 0;
            }

        tile = CreateTile(pixels);
        edges[key] = tile;
        return tile;
    }

    public void Apply() => atlas.Apply(false);

    public void Dispose()
    {
        foreach (Object item in created)
        {
            if (item == null) continue;
            if (Application.isPlaying) Object.Destroy(item);
            else Object.DestroyImmediate(item);
        }
        created.Clear();
    }

    private static float DistanceToNeighbour(float x, float y, int mask)
    {
        float d = 10f;
        if ((mask & N) != 0) d = Mathf.Min(d, 1f - y);
        if ((mask & S) != 0) d = Mathf.Min(d, y);
        if ((mask & E) != 0) d = Mathf.Min(d, 1f - x);
        if ((mask & W) != 0) d = Mathf.Min(d, x);
        if ((mask & NE) != 0) d = Mathf.Min(d, new Vector2(1f - x, 1f - y).magnitude);
        if ((mask & NW) != 0) d = Mathf.Min(d, new Vector2(x, 1f - y).magnitude);
        if ((mask & SE) != 0) d = Mathf.Min(d, new Vector2(1f - x, y).magnitude);
        if ((mask & SW) != 0) d = Mathf.Min(d, new Vector2(x, y).magnitude);
        return d;
    }

    private TileBase[] Custom(TerrainType type)
    {
        foreach (var set in tiles.Custom)
            if (set.Type == type && set.Variants != null && set.Variants.Length > 0
                && System.Array.TrueForAll(set.Variants, t => t != null))
                return set.Variants;
        return null;
    }

    // Uses your sprite's pixels for edges when its texture has Read/Write enabled.
    private Color32[] Source(TerrainType type, int variant)
    {
        TileBase[] set = Custom(type);
        Sprite sprite = set != null ? (set[variant % set.Length] as Tile)?.sprite : null;
        if (sprite == null || !sprite.texture.isReadable) return Paint(type, variant);

        Rect rect = sprite.textureRect;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = sprite.texture.GetPixel(
                    (int)(rect.x + (x + 0.5f) / size * rect.width),
                    (int)(rect.y + (y + 0.5f) / size * rect.height));
        return pixels;
    }

    private Color32[] Paint(TerrainType type, int variant)
    {
        var random = new Random(Unity.Mathematics.math.hash(
            new Unity.Mathematics.uint3(seed, (uint)type, (uint)variant)) | 1u);
        Color color = grid.ColorOf(type);
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            Color shade = color * (1f + random.NextFloat(-tiles.Grain, tiles.Grain));
            shade.a = 1f;
            pixels[i] = shade;
        }
        return pixels;
    }

    private Tile CreateTile(Color32[] pixels)
    {
        int stride = size + 2, perRow = AtlasSize / stride;
        if (slot >= perRow * perRow) throw new System.InvalidOperationException("Tile atlas is full.");
        int left = slot % perRow * stride, bottom = slot / perRow * stride;
        slot++;

        // A 1px copied border stops seams between tiles.
        var padded = new Color32[stride * stride];
        for (int y = 0; y < stride; y++)
            for (int x = 0; x < stride; x++)
                padded[y * stride + x] =
                    pixels[Mathf.Clamp(y - 1, 0, size - 1) * size + Mathf.Clamp(x - 1, 0, size - 1)];
        atlas.SetPixels32(left, bottom, stride, stride, padded);

        Sprite sprite = Sprite.Create(atlas, new Rect(left + 1, bottom + 1, size, size),
            new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        tile.colliderType = Tile.ColliderType.None;
        sprite.hideFlags = tile.hideFlags = HideFlags.DontSave;
        created.Add(sprite);
        created.Add(tile);
        return tile;
    }
}