using System;
using System.Collections.Generic;
using UnityEngine;

public enum NatureZone { Anywhere, Forest, Open }
public enum NatureType { Vegetation, Mineral }

[Serializable]
public class NatureEntry
{
    public string Name;
    [Tooltip("A prefab that only needs a Renderer.")]
    public GameObject Prefab;
    [Tooltip("Terrain types this can grow on.")]
    public TerrainType[] Biomes = { TerrainType.Plain };
    public NatureZone Zone = NatureZone.Anywhere;
    public bool Destructible = true;
    [Tooltip("Which container it goes under.")]
    public NatureType Type = NatureType.Vegetation;
    [Tooltip("On: starts small and grows over time. Off: always full size (ore, rock).")]
    public bool CanGrowUp = true;
    [Tooltip("Smallest growth when spawned (1 = full grown). Needs Can Grow Up.")]
    [Range(0.05f, 1f)] public float MinStartGrowth = 0.6f;
    [Tooltip("Largest growth when spawned. Same as Min = always that value.")]
    [Range(0.05f, 1f)] public float MaxStartGrowth = 0.95f;
    [Tooltip("Visual height in cells. Trees about 2.5, rocks about 1. 0 = keep the prefab's size.")]
    [Min(0f)] public float Height = 2.5f;
    [Tooltip("Random size difference. 0.15 = up to 15% bigger or smaller.")]
    [Range(0f, 0.5f)] public float HeightVariation = 0.15f;
    [Tooltip("Higher = picked more often. 0 = never.")]
    [Min(0f)] public float Weight = 1f;

    // 'roll' is 0..1. The lower limit keeps an object from spawning invisible.
    public float StartGrowth(float roll) =>
        Mathf.Clamp(Mathf.Lerp(MinStartGrowth, MaxStartGrowth, roll), 0.05f, 1f);

    public bool GrowsOn(TerrainType biome, bool forest) =>
        Prefab != null && Weight > 0f
        && Array.IndexOf(Biomes, biome) >= 0
        && (Zone == NatureZone.Anywhere || (Zone == NatureZone.Forest) == forest);
}

[Serializable]
public class Biome_Density
{
    public TerrainType Biome;
    [Range(0f, 1f)] public float Open;
    [Range(0f, 1f)] public float Forest;

    public Biome_Density(TerrainType biome, float open, float forest)
    {
        Biome = biome;
        Open = open;
        Forest = forest;
    }
}

// Everything the NatureGenerator needs: what can spawn, where and how often.
[CreateAssetMenu(fileName = "NatureData", menuName = "World/Nature Data")]
public class NatureData : ScriptableObject
{
    [SerializeField] private List<NatureEntry> entries = new List<NatureEntry>();

    [Header("Generation")]
    [Tooltip("Chance per cell. A biome not listed stays empty.")]
    [SerializeField]
    private Biome_Density[] densities =
    {
        new Biome_Density(TerrainType.Plain, 0.03f, 0.4f),
        new Biome_Density(TerrainType.Mountain, 0.1f, 0.25f),
        new Biome_Density(TerrainType.Water, 0.02f, 0.02f)
    };
    [SerializeField, Min(1f)] private float forestSize = 24f; // in cells
    [Tooltip("Higher = less forest.")]
    [SerializeField, Range(0f, 1f)] private float forestThreshold = 0.55f;
    [Tooltip("Cells around the world centre left empty, for spawning.")]
    [SerializeField, Min(0)] private int clearRadius = 4;

    public IReadOnlyList<NatureEntry> Entries => entries;
    public float ForestSize => forestSize;
    public float ForestThreshold => forestThreshold;
    public int ClearRadius => clearRadius;

    public Biome_Density DensityOf(TerrainType biome)
    {
        foreach (Biome_Density density in densities)
            if (density.Biome == biome) return density;
        return null;
    }

    public NatureEntry Find(string entryName) => entries.Find(e => e.Name == entryName);

    // Weighted random entry for this spot, or null. 'roll' is 0..1.
    public NatureEntry Pick(TerrainType biome, bool forest, float roll)
    {
        float total = 0f;
        foreach (NatureEntry entry in entries)
            if (entry.GrowsOn(biome, forest)) total += entry.Weight;

        float left = roll * total;
        NatureEntry last = null;
        foreach (NatureEntry entry in entries)
        {
            if (!entry.GrowsOn(biome, forest)) continue;
            last = entry;
            if ((left -= entry.Weight) <= 0f) break;
        }
        return last;
    }
}