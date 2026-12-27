using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

// Your tile art, per terrain type. Create: Project window > Create > Terrain > Tile Database.
[CreateAssetMenu(fileName = "TileDatabase", menuName = "Lib/Terrain/Tile Database ")]
public sealed class TileDatabase : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        [HideInInspector] public string Name; // Unity shows it as the list label
        [HideInInspector] public TerrainType Terrain;
        [Tooltip("One or more tiles, picked at random. Empty = generated from the terrain colour.")]
        public TileBase[] Tiles = new TileBase[0];
    }

    [SerializeField] private List<Entry> entries = new List<Entry>();

    [NonSerialized] private Dictionary<TerrainType, TileBase[]> lookup;

    // Null when the terrain has no tiles. Empty slots are skipped.
    public TileBase[] Get(TerrainType terrain)
    {
        if (lookup == null) BuildLookup();
        return lookup.TryGetValue(terrain, out TileBase[] tiles) ? tiles : null;
    }

    private void BuildLookup()
    {
        lookup = new Dictionary<TerrainType, TileBase[]>();
        foreach (Entry entry in entries)
        {
            TileBase[] tiles = Array.FindAll(entry.Tiles, t => t != null);
            if (tiles.Length > 0) lookup[entry.Terrain] = tiles;
        }
    }

    private void OnEnable() => Sync();
    private void Reset() => Sync();
    private void OnValidate() => Sync();

    // Keeps one entry per TerrainType, so new types appear automatically.
    private void Sync()
    {
        var synced = new List<Entry>();
        foreach (TerrainType terrain in Enum.GetValues(typeof(TerrainType)))
        {
            Entry entry = entries.Find(e => e.Terrain == terrain) ?? new Entry { Terrain = terrain };
            entry.Name = terrain.ToString();
            synced.Add(entry);
        }
        entries = synced;
        lookup = null;
    }
}