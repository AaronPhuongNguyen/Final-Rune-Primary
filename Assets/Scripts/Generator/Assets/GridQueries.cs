using System;
using System.Collections.Generic;
using UnityEngine;

public enum GridShape { Circle, Square }

public readonly struct CellInfo
{
    public readonly Vector2Int Position;
    public readonly GridCell Cell;

    public CellInfo(Vector2Int position, GridCell cell)
    {
        Position = position;
        Cell = cell;
    }
}

// Totals for a group of cells. Penalty values cover walkable cells only.
public struct AreaStats
{
    public int Total, Walkable, OutOfBounds;
    public float MinPenalty, MaxPenalty;
    private float penaltySum;
    private int[] typeCounts;

    public int Blocked => Total - Walkable; // includes out of bounds
    public float AveragePenalty => Walkable > 0 ? penaltySum / Walkable : 0f;
    public bool AllWalkable => Total > 0 && Walkable == Total;
    public int Count(TerrainType type) => typeCounts == null ? 0 : typeCounts[(int)type];

    internal void Reset()
    {
        Total = Walkable = OutOfBounds = 0;
        MinPenalty = MaxPenalty = penaltySum = 0f;
        if (typeCounts == null) typeCounts = new int[Enum.GetValues(typeof(TerrainType)).Length];
        else Array.Clear(typeCounts, 0, typeCounts.Length);
    }

    internal void Add(GridCell cell, bool inBounds)
    {
        Total++;
        if (!inBounds) { OutOfBounds++; return; }
        typeCounts[(int)cell.Terrain]++;
        if (!cell.Walkable) return;
        if (Walkable == 0 || cell.SpeedPenalty < MinPenalty) MinPenalty = cell.SpeedPenalty;
        if (cell.SpeedPenalty > MaxPenalty) MaxPenalty = cell.SpeedPenalty;
        penaltySum += cell.SpeedPenalty;
        Walkable++;
    }
}

public sealed class NeighborReport
{
    public CellInfo Center;
    public int Range;
    public readonly List<CellInfo> Neighbors = new List<CellInfo>(); // in bounds, centre excluded
    public AreaStats Stats;                                          // neighbours only
    public CellInfo? Best, Worst;                                    // fastest and slowest walkable neighbour
    public int Faster, Same, Slower;                                 // walkable neighbours compared with the centre

    public bool HasFasterNeighbor => Faster > 0;
    // Positive = the centre is slower than its surroundings.
    public float PenaltyVsAverage => Center.Cell.SpeedPenalty - Stats.AveragePenalty;
}

public sealed class ShapeResult
{
    public GridShape Shape;
    public Vector2 Center; // world
    public float Radius;   // game units. Square: half of the side.
    public readonly List<CellInfo> Cells = new List<CellInfo>(); // in bounds only
    public AreaStats Stats;

    public bool AllWalkable => Stats.AllWalkable; // false if part of the shape is off the map
}

public readonly struct CellComparison
{
    public readonly CellInfo A, B;
    public CellComparison(CellInfo a, CellInfo b) { A = a; B = b; }

    public float PenaltyDifference => B.Cell.SpeedPenalty - A.Cell.SpeedPenalty; // positive = B is slower
    public bool SameTerrain => A.Cell.Terrain == B.Cell.Terrain;
    public bool BothWalkable => A.Cell.Walkable && B.Cell.Walkable;
}

public sealed partial class GridData
{
    public CellComparison Compare(Vector2Int a, Vector2Int b) =>
        new CellComparison(new CellInfo(a, GetCell(a.x, a.y)), new CellInfo(b, GetCell(b.x, b.y)));

    // range: 1 = the cell itself, 3 = 3x3, 5 = 5x5 ...
    // Pass the previous report as 'reuse' to avoid allocations.
    public NeighborReport CompareArea(Vector2Int center, int range = 3, NeighborReport reuse = null)
    {
        if (range < 1 || (range & 1) == 0)
            throw new ArgumentException("Range must be a positive odd number.", nameof(range));
        if (range > 2 * Math.Max(Width, Height) + 1)
            throw new ArgumentOutOfRangeException(nameof(range), "Range is far larger than the map.");

        NeighborReport r = reuse ?? new NeighborReport();
        GridCell own = GetCell(center.x, center.y);
        r.Center = new CellInfo(center, own);
        r.Range = range;
        r.Neighbors.Clear();
        r.Stats.Reset();
        r.Best = r.Worst = null;
        r.Faster = r.Same = r.Slower = 0;

        int half = range / 2;
        for (int y = center.y - half; y <= center.y + half; y++)
            for (int x = center.x - half; x <= center.x + half; x++)
            {
                if (x == center.x && y == center.y) continue;
                bool inside = InBounds(x, y);
                GridCell cell = GetCell(x, y);
                r.Stats.Add(cell, inside);
                if (!inside) continue;

                var info = new CellInfo(new Vector2Int(x, y), cell);
                r.Neighbors.Add(info);
                if (!cell.Walkable) continue;

                if (r.Best == null || cell.SpeedPenalty < r.Best.Value.Cell.SpeedPenalty) r.Best = info;
                if (r.Worst == null || cell.SpeedPenalty > r.Worst.Value.Cell.SpeedPenalty) r.Worst = info;

                // A blocked centre counts every walkable neighbour as faster.
                if (!own.Walkable || cell.SpeedPenalty < own.SpeedPenalty) r.Faster++;
                else if (cell.SpeedPenalty > own.SpeedPenalty) r.Slower++;
                else r.Same++;
            }
        return r;
    }

    // A cell belongs to the shape when its centre is inside. radius is in game units.
    public ShapeResult Cast(GridShape shape, Vector2 center, float radius, ShapeResult reuse = null)
    {
        if (!(radius >= 0f) || radius / CellSize > 2 * Math.Max(Width, Height))
            throw new ArgumentOutOfRangeException(nameof(radius));

        ShapeResult result = reuse ?? new ShapeResult();
        result.Shape = shape;
        result.Center = center;
        result.Radius = radius;
        result.Cells.Clear();
        result.Stats.Reset();

        Vector2 c = ToLocal(center);
        float r = radius / CellSize;
        int minY = (int)Math.Ceiling(c.y - r - 0.5f), maxY = (int)Math.Floor(c.y + r - 0.5f);

        for (int y = minY; y <= maxY; y++)
        {
            float half = r;
            if (shape == GridShape.Circle)
            {
                float dy = y + 0.5f - c.y;
                half = (float)Math.Sqrt(Math.Max(0f, r * r - dy * dy));
            }
            int minX = (int)Math.Ceiling(c.x - half - 0.5f), maxX = (int)Math.Floor(c.x + half - 0.5f);

            for (int x = minX; x <= maxX; x++)
            {
                bool inside = InBounds(x, y);
                GridCell cell = GetCell(x, y);
                result.Stats.Add(cell, inside);
                if (inside) result.Cells.Add(new CellInfo(new Vector2Int(x, y), cell));
            }
        }
        return result;
    }
}