using System;
using UnityEngine;
using UnityEngine.Tilemaps;

[Serializable]
public class Tile_Settings
{
    [Serializable]
    public class Set
    {
        public TerrainType Type;
        [Tooltip("Your own art (Tile, Rule Tile...). Empty = generated from the terrain colour.")]
        public TileBase[] Variants;
    }

    public Set[] Custom = new Set[0];
    [Range(8, 128)] public int PixelsPerTile = 128;
    [Tooltip("Variants of each generated tile.")]
    [Range(1, 4)] public int Variants = 4;
    [Tooltip("Brightness noise on generated tiles.")]
    [Range(0f, 0.3f)] public float Grain = 0.08f;
    public int SortingOrder = -100;
}

[Serializable]
public class Blend_Settings
{
    public bool Enabled = true;
    [Tooltip("Solid ragged edge, as a fraction of a tile.")]
    [Range(0f, 0.4f)] public float EdgeWidth = 0.18f;
    [Tooltip("How far loose grains fly, as a fraction of a tile.")]
    [Range(0.1f, 1f)] public float ScatterWidth = 0.6f;
    [Range(0f, 1f)] public float ScatterDensity = 0.45f;
}

[Serializable]
public class Loading_Settings
{
    [Range(16, 128)] public int ChunkSize = 64;
    [Tooltip("Main thread time spent placing tiles each frame.")]
    [Range(1f, 30f)] public float FrameBudgetMs = 6f;
}