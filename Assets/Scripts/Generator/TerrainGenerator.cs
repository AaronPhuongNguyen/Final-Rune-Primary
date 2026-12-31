using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Tilemaps;
using Debug = UnityEngine.Debug;

public enum TileResolution { Low = 16, Medium = 32, High = 64, Ultra = 128 }

// Draws the whole map as one surface. The shader blends the terrain types.
public class TerrainGenerator : MonoBehaviour
{
    #region Inspector
    [Tooltip("A material using the World/TerrainBlend shader.")]
    [SerializeField] private Material terrainMaterial;
    [Tooltip("Pixels per cell. Higher is sharper and uses more memory.")]
    [SerializeField] private TileResolution resolution = TileResolution.Medium;
    [SerializeField] private int sortingOrder = -100;
    [Tooltip("Optional. Empty = textures are generated from the terrain colours.")]
    [SerializeField] private TileDatabase database;

    [Header("Water")]
    [Tooltip("A material using the World/Water2D shader.")]
    [SerializeField] private Material waterMaterial;
    [Tooltip("Cells from the shore until the water has its deep colour.")]
    [SerializeField, Range(1, 30)] private int deepAfter = 8;
    [Tooltip("Depth in the middle of a wide river. The deep ocean is 0.75 to 1.")]
    [SerializeField, Range(0f, 0.7f)] private float riverDepth = 0.55f;
    #endregion

    public event Action Generated;
    public bool IsGenerating { get; private set; }
    public float Progress { get; private set; }

    private const int Types = 8;
    private const int Variants = 4; // the shader expects 4 layers per type

    private CancellationTokenSource cancel;
    private MeshRenderer ground, water;
    private Mesh groundMesh, waterMesh;
    private Texture2D cellMap, waterMask;
    private Texture2DArray layers;

    #region Init
    // Number of times GenerateAsync invokes step: one per terrain type, then ground and water.
    public static int StepCount(int width, int height) => Types + 2;

    // Call from the main thread. True when the terrain is visible.
    public async Task<bool> GenerateAsync(GridGenerator grid, Action step = null, CancellationToken external = default)
    {
        if (grid == null || !grid.IsReady || terrainMaterial == null)
        {
            Debug.LogWarning("TerrainGenerator needs a generated GridGenerator and a Terrain Material.", this);
            return false;
        }

        cancel?.Cancel();
        var source = cancel = CancellationTokenSource.CreateLinkedTokenSource(external);
        var token = source.Token;
        IsGenerating = true;
        Progress = 0f;

        try
        {
            if (ground != null) ground.enabled = false;
            if (water != null) water.enabled = false;
            long started = Stopwatch.GetTimestamp();
            int done = 0;

            void Advance()
            {
                Progress = ++done / (float)StepCount(grid.Width, grid.Height);
                step?.Invoke();
            }

            int size = (int)resolution;
            if (layers != null) Destroy(layers);
            layers = new Texture2DArray(size, size, Types * Variants, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Repeat
            };

            for (int type = 0; type < Types; type++)
            {
                for (int v = 0; v < Variants; v++)
                    layers.SetPixels32(LayerPixels(grid, (TerrainType)type, v, size), type * Variants + v);
                Advance();
                await Task.Yield();
                if (this == null || token.IsCancellationRequested) return false;
            }
            layers.Apply(true, true); // builds the mipmaps

            TerrainType[] cells = grid.CopyCells();
            BuildGround(grid, cells);
            Advance();

            if (!await BuildWater(grid, cells, token)) return false;
            Advance();

            double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            Debug.Log($"Terrain built in {ms:F0} ms", this);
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
        if (groundMesh != null) Destroy(groundMesh);
        if (waterMesh != null) Destroy(waterMesh);
        if (cellMap != null) Destroy(cellMap);
        if (waterMask != null) Destroy(waterMask);
        if (layers != null) Destroy(layers);
    }
    #endregion

    #region Ground
    private void BuildGround(GridGenerator grid, TerrainType[] cells)
    {
        int width = grid.Width, height = grid.Height;
        var pixels = new Color32[cells.Length];
        for (int i = 0; i < cells.Length; i++) pixels[i] = new Color32((byte)cells[i], 0, 0, 255);

        if (cellMap != null) Destroy(cellMap);
        cellMap = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        cellMap.SetPixels32(pixels);
        cellMap.Apply(false, true);

        if (ground == null)
        {
            var surface = new GameObject("Ground", typeof(MeshFilter), typeof(MeshRenderer));
            surface.transform.SetParent(transform, false);
            ground = surface.GetComponent<MeshRenderer>();
            groundMesh = new Mesh { name = "Ground" };
            surface.GetComponent<MeshFilter>().sharedMesh = groundMesh;
        }

        float w = width * grid.CellSize, h = height * grid.CellSize;
        groundMesh.Clear();
        groundMesh.vertices = new[] { Vector3.zero, new Vector3(0f, h), new Vector3(w, h), new Vector3(w, 0f) };
        groundMesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        groundMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        groundMesh.RecalculateBounds();

        ground.transform.position = grid.Origin;
        ground.sharedMaterial = terrainMaterial;
        ground.sortingOrder = sortingOrder;

        var block = new MaterialPropertyBlock();
        block.SetTexture("_CellMap", cellMap);
        block.SetTexture("_Layers", layers);
        block.SetVector("_MapSize", new Vector4(width, height, 0f, 0f));
        ground.SetPropertyBlock(block);
        ground.enabled = true;
    }

    // Your tile's sprite when the database has one, otherwise a soft noise of the terrain colour.
    private Color32[] LayerPixels(GridGenerator grid, TerrainType type, int variant, int size)
    {
        TileBase[] set = database != null ? database.Get(type) : null;
        if (set != null && set.Length > 0 && set[variant % set.Length] is Tile tile && tile.sprite != null)
            return ReadSprite(tile.sprite, size);

        Color color = grid.ColorOf(type);
        var pixels = new Color32[size * size];
        float offset = (int)type * 13.7f + variant * 5.3f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // Waves that repeat exactly once per cell, so there are no seams.
                float u = x * 2f * Mathf.PI / size, v = y * 2f * Mathf.PI / size;
                float soft = Mathf.Sin(2f * u + 3f * Mathf.Sin(v + offset)) * Mathf.Sin(3f * v + 2f * Mathf.Sin(u - offset));
                float grain = Mathf.Repeat(Mathf.Sin(x * 12.9898f + y * 78.233f + offset) * 43758.5453f, 1f) - 0.5f;
                Color shade = color * (1f + soft * 0.04f + grain * 0.07f);
                shade.a = 1f;
                pixels[y * size + x] = shade;
            }
        return pixels;
    }

    // Copies through the GPU, so the sprite does not need Read/Write enabled.
    private static Color32[] ReadSprite(Sprite sprite, int size)
    {
        Texture2D sheet = sprite.texture;
        Rect rect = sprite.textureRect;
        RenderTexture target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        Graphics.Blit(sheet, target,
            new Vector2(rect.width / sheet.width, rect.height / sheet.height),
            new Vector2(rect.x / sheet.width, rect.y / sheet.height));

        RenderTexture.active = target;
        var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0, 0, size, size), 0, 0);
        Color32[] pixels = copy.GetPixels32();

        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);
        Destroy(copy);
        return pixels;
    }
    #endregion

    #region Water
    // One animated layer over all river and ocean cells.
    private async Task<bool> BuildWater(GridGenerator grid, TerrainType[] cells, CancellationToken token)
    {
        if (waterMaterial == null)
        {
            Debug.LogWarning("TerrainGenerator has no Water Material, so the water is not animated.", this);
            return true;
        }

        int width = grid.Width, height = grid.Height, depthRange = deepAfter;
        float riverMax = riverDepth;
        Color32[] pixels = await Task.Run(() => PaintWater(cells, width, height, depthRange, riverMax), token);
        if (this == null || token.IsCancellationRequested) return false;

        if (waterMask != null) Destroy(waterMask);
        waterMask = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        waterMask.SetPixels32(pixels);
        waterMask.Apply(false, true);

        if (water == null)
        {
            var surface = new GameObject("Water", typeof(MeshFilter), typeof(MeshRenderer));
            surface.transform.SetParent(transform, false);
            water = surface.GetComponent<MeshRenderer>();
            waterMesh = new Mesh { name = "Water" };
            surface.GetComponent<MeshFilter>().sharedMesh = waterMesh;
        }

        float w = width * grid.CellSize, h = height * grid.CellSize;
        waterMesh.Clear();
        waterMesh.vertices = new[] { Vector3.zero, new Vector3(0f, h), new Vector3(w, h), new Vector3(w, 0f) };
        waterMesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
        waterMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        waterMesh.RecalculateBounds();

        water.transform.position = grid.Origin;
        water.sharedMaterial = waterMaterial;
        water.sortingOrder = sortingOrder + 1; // just above the terrain

        var block = new MaterialPropertyBlock();
        block.SetTexture("_WaterMask", waterMask);
        block.SetVector("_MaskSize", new Vector4(width, height, 0f, 0f));
        block.SetFloat("_CurveStrength", terrainMaterial.GetFloat("_CurveStrength"));
        block.SetFloat("_CurveSize", terrainMaterial.GetFloat("_CurveSize"));
        water.SetPropertyBlock(block);
        water.enabled = true;
        return true;
    }

    private static bool IsSea(TerrainType type) => type == TerrainType.Water || type == TerrainType.DeepWater;
    private static bool IsWater(TerrainType type) => IsSea(type) || type == TerrainType.River;

    // R = water, G = depth, BA = direction the river flows.
    private static Color32[] PaintWater(TerrainType[] cells, int width, int height, int depthRange, float riverMax)
    {
        int[] fromShore = Distance(cells, width, height, t => !IsWater(t), IsWater);
        int[] fromSea = Distance(cells, width, height, IsSea, t => t == TerrainType.River);
        var pixels = new Color32[cells.Length];

        for (int i = 0; i < cells.Length; i++)
        {
            TerrainType type = cells[i];
            float depth = 0f;
            Vector2 flow = Vector2.zero;

            if (IsWater(type))
            {
                depth = fromShore[i] < 0 ? 1f : Mathf.Clamp01((fromShore[i] - 1f) / depthRange);
                if (type == TerrainType.DeepWater) depth = Mathf.Max(depth, 0.75f);
                // Rivers deepen from the banks to the middle, but stay shallower than the deep ocean.
                if (type == TerrainType.River)
                    depth = riverMax * Mathf.Clamp01(0.75f + (fromShore[i] - 1) * 0.125f);
            }

            // Downstream = towards neighbours that are closer to the sea.
            if (type == TerrainType.River && fromSea[i] > 0)
            {
                int x = i % width, y = i / width;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        int other = fromSea[ny * width + nx];
                        if (other >= 0 && other < fromSea[i]) flow += new Vector2(dx, dy);
                    }
                flow.Normalize();
            }

            pixels[i] = new Color32(
                (byte)(IsWater(type) ? 255 : 0),
                (byte)(depth * 255f),
                (byte)(128 + Mathf.RoundToInt(flow.x * 127f)),
                (byte)(128 + Mathf.RoundToInt(flow.y * 127f)));
        }
        return pixels;
    }

    // Steps from the nearest start cell, moving only through 'pass' cells. -1 = never reached.
    private static int[] Distance(TerrainType[] cells, int width, int height,
        System.Predicate<TerrainType> start, System.Predicate<TerrainType> pass)
    {
        var distance = new int[cells.Length];
        var open = new Queue<int>();
        for (int i = 0; i < cells.Length; i++)
        {
            if (start(cells[i])) open.Enqueue(i);
            else distance[i] = -1;
        }

        while (open.Count > 0)
        {
            int i = open.Dequeue(), x = i % width, y = i / width;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int next = ny * width + nx;
                    if (distance[next] >= 0 || !pass(cells[next])) continue;
                    distance[next] = distance[i] + 1;
                    open.Enqueue(next);
                }
        }
        return distance;
    }
    #endregion
}