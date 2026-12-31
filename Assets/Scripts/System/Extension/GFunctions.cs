using System.Threading.Tasks;
using UnityEngine;

// Grid-aware movement: slowed by each cell's speed penalty, stopped by blocked cells and the map edge.
// The object is treated as a point (its transform position).
public static partial class GFunctions
{
    private const float MinSpeedFactor = 0.1f; // a walkable cell never stops an object completely

    private static GridGenerator cachedGrid;

    // Finds the scene's grid. Returns false if nothing moved.
    public static bool Move(Transform obj, Vector2 dir, float speed = 1f,
        MoveType type = MoveType.Normal, float range = 0f,
        bool useDelta = true, float deltaTimeFallback = FallbackDeltaTime)
    {
        if (cachedGrid == null) cachedGrid = Object.FindAnyObjectByType<GridGenerator>();
        return Move(obj, cachedGrid, dir, speed, type, range, useDelta, deltaTimeFallback);
    }

    // Normal:   one step this frame, sliding along walls. Ignored while sliding.
    // Slide:    up to 'range' units, stops at the first wall.
    // Teleport: jumps up to 'range' units, never past a wall.
    public static bool Move(Transform obj, GridGenerator grid, Vector2 dir, float speed = 1f,
        MoveType type = MoveType.Normal, float range = 0f,
        bool useDelta = true, float deltaTimeFallback = FallbackDeltaTime)
    {
        if (obj == null || grid == null || !grid.IsReady || dir == Vector2.zero) return false;

        switch (type)
        {
            case MoveType.Normal:
                if (ActiveSlides.ContainsKey(obj)) return false;
                float dt = useDelta ? Time.deltaTime : deltaTimeFallback;
                Vector2 from = obj.position;
                Vector2 delta = dir * (speed * SpeedFactor(grid, from) * dt);
                return Apply(obj, Trace(grid, from, delta, true));

            case MoveType.Slide:
                if (range <= 0f || speed <= 0f) return false;
                SlideOnGrid(obj, grid, dir.normalized, speed, range);
                return true;

            case MoveType.Teleport:
                if (range <= 0f) return false;
                ActiveSlides.Remove(obj); // cancels a running slide
                return Apply(obj, Trace(grid, obj.position, dir.normalized * range, false));
        }
        return false;
    }

    private static async void SlideOnGrid(Transform obj, GridGenerator grid, Vector2 dir, float speed, float range)
    {
        int id = ++lastSlideId;
        ActiveSlides[obj] = id;
        float remaining = range;

        while (remaining > 0f)
        {
            await Task.Yield();
            if (!IsCurrentSlide(obj, id) || grid == null || !grid.IsReady) break;

            Vector2 from = obj.position;
            float length = Mathf.Min(remaining, speed * SpeedFactor(grid, from) * Time.deltaTime);
            Vector2 next = Trace(grid, from, dir * length, false);
            Apply(obj, next);
            if (Vector2.Distance(from, next) < length - 0.0001f) break; // hit a wall
            remaining -= length;
        }

        if (ActiveSlides.TryGetValue(obj, out int current) && current == id)
            ActiveSlides.Remove(obj);
    }

    // SpeedPenalty is read as a fraction: 0 = full speed, 0.3 = 30% slower.
    private static float SpeedFactor(GridGenerator grid, Vector2 position)
        => Mathf.Clamp(1f - grid.GetCell(position).SpeedPenalty, MinSpeedFactor, 1f);

    // Walks the line in steps shorter than a cell, so fast objects can't skip over a wall.
    private static Vector2 Trace(GridGenerator grid, Vector2 from, Vector2 delta, bool slideAlongWalls)
    {
        float size = grid.CellSize;
        Vector2 min = grid.Origin;
        Vector2 max = min + new Vector2(grid.Width, grid.Height) * size - Vector2.one * (size * 0.001f);
        from = Vector2.Max(min, Vector2.Min(max, from)); // bring strays back inside the border

        int count = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / (size * 0.45f)));
        Vector2 step = delta / count;

        for (int i = 0; i < count; i++)
        {
            if (CanStep(grid, from, from + step)) from += step;
            else if (!slideAlongWalls) break;
            else if (step.x != 0f && CanStep(grid, from, from + new Vector2(step.x, 0f))) from.x += step.x;
            else if (step.y != 0f && CanStep(grid, from, from + new Vector2(0f, step.y))) from.y += step.y;
            else break;
        }
        return from;
    }

    private static bool CanStep(GridGenerator grid, Vector2 from, Vector2 to)
    {
        Vector2Int a = grid.WorldToCell(from), b = grid.WorldToCell(to);
        if (a == b) return true; // same cell: no lookup needed
        if (!grid.InBounds(b.x, b.y)) return false;
        if (!grid.IsWalkable(a.x, a.y)) return true; // let a stuck object get out
        if (!grid.IsWalkable(b.x, b.y)) return false;
        // No cutting diagonally past a blocked corner.
        return a.x == b.x || a.y == b.y || (grid.IsWalkable(b.x, a.y) && grid.IsWalkable(a.x, b.y));
    }

    private static bool Apply(Transform obj, Vector2 position)
    {
        Vector3 next = new Vector3(position.x, position.y, obj.position.z);
        if (next == obj.position) return false;
        obj.position = next;
        return true;
    }
}