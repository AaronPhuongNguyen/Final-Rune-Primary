using System;
using UnityEngine;

[Flags]
public enum TerrainMask
{
    None = 0,
    Sand = 1 << (int)TerrainType.Sand,
    Mud = 1 << (int)TerrainType.Mud,
    Plain = 1 << (int)TerrainType.Plain,
    Mountain = 1 << (int)TerrainType.Mountain
}

[Serializable]
public class Nature_Settings
{
    [Serializable]
    public class Entry
    {
        public NatureKind Kind;
        public TerrainMask Terrain;
        [Tooltip("Chance per matching cell.")]
        [Range(0f, 1f)] public float Density;
        [Tooltip("0 = spread evenly, 1 = only in clumps (forests, veins).")]
        [Range(0f, 1f)] public float Clumping;
        [Min(1f)] public float MaxHealth;
        [Range(0, NatureObject.MaxHardness)] public int Hardness;
        [Tooltip("Size as a fraction of a cell.")]
        [Range(0.1f, 1f)] public float Size;
        [Tooltip("Empty = a simple generated shape.")]
        public Sprite[] Sprites;
        public Color Color;

        public Entry(NatureKind kind, TerrainMask terrain, float density, float clumping,
            float health, int hardness, float size, Color color)
        {
            Kind = kind;
            Terrain = terrain;
            Density = density;
            Clumping = clumping;
            MaxHealth = health;
            Hardness = hardness;
            Size = size;
            Color = color;
        }
    }

    // The first entry that succeeds takes the cell, so rare ones come first.
    public Entry[] Entries =
    {
        new Entry(NatureKind.IronOre, TerrainMask.Mountain, 0.05f, 0.8f, 150f, 3, 0.8f, new Color(0.75f, 0.45f, 0.3f)),
        new Entry(NatureKind.Stone, TerrainMask.Mountain | TerrainMask.Mud, 0.08f, 0.5f, 100f, 2, 0.75f, new Color(0.35f, 0.35f, 0.38f)),
        new Entry(NatureKind.Tree, TerrainMask.Plain, 0.25f, 0.9f, 80f, 1, 0.95f, new Color(0.1f, 0.4f, 0.15f)),
        new Entry(NatureKind.Bush, TerrainMask.Plain | TerrainMask.Mud, 0.03f, 0.3f, 30f, 0, 0.7f, new Color(0.2f, 0.55f, 0.2f)),
        new Entry(NatureKind.Grass, TerrainMask.Plain, 0.12f, 0.4f, 5f, 0, 0.6f, new Color(0.6f, 0.85f, 0.35f))
    };

    [Tooltip("Size of clumps, in cells.")]
    [Min(4f)] public float ClumpScale = 25f;
    [Tooltip("Random size variation.")]
    [Range(0f, 0.3f)] public float SizeJitter = 0.15f;
    public int SortingOrder = -50;
}

[Serializable]
public class NatureView_Settings
{
    [Range(8, 64)] public int ChunkSize = 16;
    [Tooltip("Extra chunks kept around the camera.")]
    [Range(0, 3)] public int Margin = 1;
    [Tooltip("Limit on visible chunks per axis when zoomed far out.")]
    [Range(4, 40)] public int MaxChunksPerAxis = 16;
    [Tooltip("Main thread time spent showing chunks each frame.")]
    [Range(0.5f, 10f)] public float FrameBudgetMs = 2f;
}