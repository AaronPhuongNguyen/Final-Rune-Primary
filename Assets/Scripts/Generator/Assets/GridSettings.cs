using System;
using UnityEngine;

// Order matters: it is the index into TerrainSettings.
public enum TerrainType : byte { DeepWater, Water, River, Sand, Mud, Plain, Mountain, Peak }

public readonly struct GridCell
{
    public readonly TerrainType Terrain;
    public readonly bool Walkable;
    public readonly float SpeedPenalty; // 0.25 = 25% slower
    public float SpeedMultiplier => Walkable ? 1f - SpeedPenalty : 0f;

    public GridCell(TerrainType terrain, bool walkable, float speedPenalty)
    {
        Terrain = terrain;
        Walkable = walkable;
        SpeedPenalty = speedPenalty;
    }
}

[Serializable]
public class Map_Settings
{
    public const int MinSize = 64, MaxSize = 1800;

    [Range(MinSize, MaxSize)] public int Width = 300;
    [Range(MinSize, MaxSize)] public int Height = 300;
    [Min(0.01f)] public float CellSize = 1f;
    [Tooltip("On = a new seed every generation.")]
    public bool RandomSeed = false;
    public uint Seed = 20080601;
}

[Serializable]
public class Noise_Settings
{
    [Tooltip("Size of land features, in cells.")]
    [Min(8f)] public float Scale = 90f;
    [Range(1, 7)] public int Octaves = 5;
    [Range(0.1f, 0.9f)] public float Persistence = 0.5f;
    [Range(1.5f, 3f)] public float Lacunarity = 2f;

    [Header("Height levels (0..1)")]
    [Range(0f, 1f)] public float WaterLevel = 0.34f;
    [Range(0f, 1f)] public float MountainLevel = 0.68f;
    [Range(0f, 1f)] public float PeakLevel = 0.8f;
    [Tooltip("Mountain patches smaller than this become plain.")]
    [Min(0)] public int MinMountainPatch = 30;
}

[Serializable]
public class Coast_Settings
{
    [Tooltip("Guaranteed ocean along the border, in cells.")]
    [Min(2)] public int OceanWidth = 8;
    [Tooltip("Distance over which land rises from the ocean.")]
    [Min(1)] public int FalloffWidth = 35;
    [Tooltip("How uneven the coastline is, in cells.")]
    [Min(0f)] public float Jitter = 12f;
    [Min(1)] public int SandWidth = 4;
    [Tooltip("Water farther than this from land is deep.")]
    [Min(1)] public int ShallowWidth = 6;
}

[Serializable]
public class River_Settings
{
    [Range(0, 12)] public int Count = 2;
    [Range(1f, 10f)] public float SourceRadius = 1.2f;
    [Range(1f, 16f)] public float MouthRadius = 3.5f;
    [Tooltip("Side-to-side bend, in cells.")]
    [Range(0f, 60f)] public float Meander = 18f;
    [Tooltip("Distance between bends, in cells.")]
    [Range(30f, 300f)] public float Wavelength = 80f;
    [Min(0)] public int MudBank = 2;
    [Tooltip("Shortest river, as a fraction of the smaller map side.")]
    [Range(0.1f, 0.8f)] public float MinLength = 0.4f;
}

[Serializable]
public class Terrain_Settings
{
    [Serializable]
    public class Rule
    {
        public bool Walkable = true;
        [Range(0f, 1f)] public float SpeedPenalty;
        public Color Color;

        public Rule(bool walkable, float penalty, Color color)
        {
            Walkable = walkable;
            SpeedPenalty = penalty;
            Color = color;
        }
    }

    public Rule DeepWater = new Rule(false, 1f, new Color(0.05f, 0.2f, 0.5f));
    public Rule Water = new Rule(true, 0.65f, new Color(0.15f, 0.45f, 0.8f));
    public Rule River = new Rule(true, 0.55f, new Color(0.3f, 0.7f, 0.95f));
    public Rule Sand = new Rule(true, 0.25f, new Color(0.9f, 0.82f, 0.55f));
    public Rule Mud = new Rule(true, 0.25f, new Color(0.45f, 0.32f, 0.2f));
    public Rule Plain = new Rule(true, 0.05f, new Color(0.4f, 0.7f, 0.3f));
    public Rule Mountain = new Rule(true, 0.2f, new Color(0.5f, 0.5f, 0.5f));
    public Rule Peak = new Rule(false, 1f, new Color(0.9f, 0.9f, 0.92f));

    public Rule Get(TerrainType type)
    {
        switch (type)
        {
            case TerrainType.DeepWater: return DeepWater;
            case TerrainType.Water: return Water;
            case TerrainType.River: return River;
            case TerrainType.Sand: return Sand;
            case TerrainType.Mud: return Mud;
            case TerrainType.Mountain: return Mountain;
            case TerrainType.Peak: return Peak;
            default: return Plain;
        }
    }
}

[Serializable]
public class Gizmo_Settings
{
    public bool Show = true;
    [Tooltip("Largest preview side. Higher is sharper but slows the editor.")]
    [Range(64, 600)] public int Resolution = 300;
}