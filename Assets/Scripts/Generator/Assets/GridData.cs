using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

public enum PathMode
{
    Smart, // lowest travel time, speed penalties included
    Fast   // straight line, detours only around blocked cells, penalties ignored
}

public enum PathStatus
{
    Success,  // reaches the requested cell
    Adjusted, // destination was blocked or cut off, ends at the nearest reachable cell
    Failed    // map not ready, or no walkable cell at all
}

public sealed class PathResult
{
    public PathStatus Status = PathStatus.Failed;
    public PathMode Mode;
    public Vector2[] Points = Array.Empty<Vector2>(); // world waypoints, Points[0] is the start
    public float Distance;         // game units to walk
    public float TravelCost;       // game units weighted by terrain slowness
    public float MaxPenalty;       // worst speed penalty on the route
    public Vector2 RequestedDestination;
    public Vector2 Destination;    // where the route really ends
    public Vector2Int DestinationCell;
    public bool StartAdjusted;     // the start was blocked and was moved
    public double ElapsedMs;

    public bool Found => Status != PathStatus.Failed;
    public float AveragePenalty => TravelCost > 0f ? 1f - Distance / TravelCost : 0f; // time-equivalent penalty
    public float EstimatedTime(float speed) => speed > 0f ? TravelCost / speed : float.PositiveInfinity;
}

// Immutable snapshot of one generated map. Pure C#, safe to read from any thread.
public sealed partial class GridData
{
    public readonly int Width, Height;
    public readonly float CellSize;
    public readonly Vector2 Origin;

    private readonly TerrainType[] cells;
    private readonly bool[] walkable;  // by terrain type
    private readonly float[] penalty;  // by terrain type
    private readonly float[] cost;     // by terrain type, time to cross 1 cell
    private readonly float minCost = float.MaxValue;
    private readonly int[] region;     // connected area of each cell, 0 = blocked
    private readonly ConcurrentBag<Search> pool = new ConcurrentBag<Search>();

    private const float MinSpeed = 0.05f; // a walkable cell with 100% penalty is very slow, not infinite
    private const float Diagonal = 1.41421356f;

    // 'cells' is not copied. The caller must not modify it afterwards.
    public GridData(TerrainType[] cells, int width, int height, float cellSize, Vector2 origin, Terrain_Settings terrain)
    {
        this.cells = cells;
        Width = width;
        Height = height;
        CellSize = cellSize;
        Origin = origin;

        int types = Enum.GetValues(typeof(TerrainType)).Length;
        walkable = new bool[types];
        penalty = new float[types];
        cost = new float[types];
        for (int i = 0; i < types; i++)
        {
            Terrain_Settings.Rule rule = terrain.Get((TerrainType)i);
            walkable[i] = rule.Walkable;
            penalty[i] = rule.SpeedPenalty;
            cost[i] = 1f / Math.Max(MinSpeed, 1f - rule.SpeedPenalty);
            if (rule.Walkable) minCost = Math.Min(minCost, cost[i]);
        }
        if (minCost == float.MaxValue) minCost = 1f;
        region = LabelRegions();
    }

    // Same cells with new rules.
    public GridData WithRules(Terrain_Settings terrain) => new GridData(cells, Width, Height, CellSize, Origin, terrain);

    public TerrainType[] CopyCells() => (TerrainType[])cells.Clone();

    public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;
    public bool IsWalkable(int x, int y) => InBounds(x, y) && walkable[(int)cells[y * Width + x]];

    public GridCell GetCell(int x, int y)
    {
        TerrainType type = InBounds(x, y) ? cells[y * Width + x] : TerrainType.DeepWater;
        int t = (int)type;
        return new GridCell(type, InBounds(x, y) && walkable[t], penalty[t]);
    }

    public Vector2Int WorldToCell(Vector2 world)
    {
        Vector2 local = (world - Origin) / CellSize;
        return new Vector2Int((int)Math.Floor(local.x), (int)Math.Floor(local.y));
    }

    public Vector2 CellToWorld(int x, int y) => Origin + new Vector2(x + 0.5f, y + 0.5f) * CellSize;

    // True when a straight walk from a to b never touches a blocked cell.
    public bool HasLineOfSight(Vector2 a, Vector2 b) => Trace(ToLocal(a), ToLocal(b), out _, out _);

    private Vector2 ToLocal(Vector2 world) => (world - Origin) / CellSize;

    #region Pathfinding
    public PathResult FindPath(Vector2 from, Vector2 to, PathMode mode = PathMode.Smart, CancellationToken token = default)
    {
        long started = Stopwatch.GetTimestamp();
        var result = new PathResult { Mode = mode, RequestedDestination = to, Destination = from };

        Vector2 a = ToLocal(from), b = ToLocal(to);

        // Start: snap to a walkable cell if needed.
        int sx = Clamp((int)Math.Floor(a.x), Width), sy = Clamp((int)Math.Floor(a.y), Height);
        int start = sy * Width + sx;
        bool startOutside = !InBounds((int)Math.Floor(a.x), (int)Math.Floor(a.y));
        if (startOutside || region[start] == 0)
        {
            start = Nearest(sx, sy, 0, token);
            if (start < 0) return result;
            result.StartAdjusted = true;
            a = Centre(start);
        }

        // Goal: must be in the same region as the start, so A* never searches in vain.
        int tx = (int)Math.Floor(b.x), ty = (int)Math.Floor(b.y);
        bool exact = InBounds(tx, ty) && region[ty * Width + tx] == region[start];
        int goal = exact ? ty * Width + tx : Nearest(Clamp(tx, Width), Clamp(ty, Height), region[start], token);
        if (!exact) b = Centre(goal);

        Vector2[] points;
        if (mode == PathMode.Fast && Trace(a, b, out _, out _))
            points = new[] { a, b };
        else
        {
            if (!pool.TryTake(out Search search)) search = new Search(cells.Length);
            try { points = BuildPoints(search, start, goal, a, b, mode, token); }
            finally { pool.Add(search); }
        }

        for (int i = 1; i < points.Length; i++)
        {
            Trace(points[i - 1], points[i], out float travel, out float worst);
            result.Distance += (points[i] - points[i - 1]).magnitude * CellSize;
            result.TravelCost += travel * CellSize;
            result.MaxPenalty = Math.Max(result.MaxPenalty, worst);
        }

        for (int i = 0; i < points.Length; i++) points[i] = Origin + points[i] * CellSize;
        result.Points = points;
        result.Destination = points[points.Length - 1];
        result.DestinationCell = new Vector2Int(goal % Width, goal / Width);
        result.Status = exact ? PathStatus.Success : PathStatus.Adjusted;
        result.ElapsedMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        return result;
    }

    // Runs A*, then removes waypoints that are not needed. Returns points in cell units.
    private Vector2[] BuildPoints(Search s, int start, int goal, Vector2 a, Vector2 b, PathMode mode, CancellationToken token)
    {
        Run(s, start, goal, mode, token);

        int count = 1;
        for (int n = goal; n != start; n = s.Parent[n]) count++;

        // [exact start, cell centres..., exact end]
        var raw = new Vector2[count + 2];
        int node = goal;
        for (int i = count; i >= 1; i--)
        {
            raw[i] = Centre(node);
            if (node != start) node = s.Parent[node];
        }
        raw[0] = a;
        raw[count + 1] = b;

        // Skip the first and last cell centres when the exact positions can connect directly.
        int first = Trace(a, raw[2], out _, out _) ? 2 : 1;
        int last = count - 1 >= first && Trace(raw[count - 1], b, out _, out _) ? count - 1 : count;

        var kept = new Vector2[count + 2];
        int k = 0;
        kept[k++] = a;
        Vector2 previous = a;
        for (int i = first; i <= last; i++)
        {
            Vector2 next = i < last ? raw[i + 1] : b;
            bool needed = mode == PathMode.Fast
                ? !Trace(kept[k - 1], next, out _, out _)  // cut every corner that is safe
                : !SameDirection(previous, raw[i], next);  // keep the exact cheapest route
            if (needed) kept[k++] = raw[i];
            previous = raw[i];
        }
        kept[k++] = b;
        Array.Resize(ref kept, k);
        return kept;
    }

    private static bool SameDirection(Vector2 a, Vector2 b, Vector2 c)
    {
        Vector2 u = b - a, v = c - b;
        return Math.Abs(u.x * v.y - u.y * v.x) < 1e-4f && u.x * v.x + u.y * v.y > 0f;
    }

    // A*, 8 directions, no corner cutting. start and goal are in the same region.
    private void Run(Search s, int start, int goal, PathMode mode, CancellationToken token)
    {
        s.Begin();
        int open = s.Id * 2, closed = open + 1;
        int gx = goal % Width, gy = goal / Width;
        bool smart = mode == PathMode.Smart;
        float weight = smart ? minCost : 1.2f; // Fast trades exactness for fewer visited cells

        s.G[start] = 0f;
        s.State[start] = open;
        s.Push(start, 0f);

        int visited = 0;
        while (s.Count > 0)
        {
            int current = s.Pop();
            if (s.State[current] == closed) continue;
            if (current == goal) return;
            s.State[current] = closed;
            if ((++visited & 4095) == 0) token.ThrowIfCancellationRequested();

            int cx = current % Width, cy = current / Width;
            float g = s.G[current];
            float here = smart ? cost[(int)cells[current]] : 1f;

            bool w = cx > 0 && region[current - 1] != 0;
            bool e = cx < Width - 1 && region[current + 1] != 0;
            bool south = cy > 0 && region[current - Width] != 0;
            bool north = cy < Height - 1 && region[current + Width] != 0;

            if (w) Relax(current - 1, 1f);
            if (e) Relax(current + 1, 1f);
            if (south) Relax(current - Width, 1f);
            if (north) Relax(current + Width, 1f);
            if (w && south) Relax(current - Width - 1, Diagonal);
            if (e && south) Relax(current - Width + 1, Diagonal);
            if (w && north) Relax(current + Width - 1, Diagonal);
            if (e && north) Relax(current + Width + 1, Diagonal);

            void Relax(int next, float length)
            {
                int state = s.State[next];
                if (state == closed || region[next] == 0) return;
                // Half of the step is in each cell.
                float step = smart ? length * 0.5f * (here + cost[(int)cells[next]]) : length;
                float ng = g + step;
                if (state == open && ng >= s.G[next]) return;

                s.G[next] = ng;
                s.Parent[next] = current;
                s.State[next] = open;

                int dx = Math.Abs(next % Width - gx), dy = Math.Abs(next / Width - gy);
                float h = Math.Max(dx, dy) + (Diagonal - 1f) * Math.Min(dx, dy);
                s.Push(next, ng + h * weight * 1.0001f); // tiny bias breaks ties
            }
        }
        throw new InvalidOperationException("No path inside a connected region.");
    }

    // Walks the segment a-b (cell units). travel = length weighted by terrain cost.
    private bool Trace(Vector2 a, Vector2 b, out float travel, out float worst)
    {
        travel = worst = 0f;
        int x = (int)Math.Floor(a.x), y = (int)Math.Floor(a.y);
        int ex = (int)Math.Floor(b.x), ey = (int)Math.Floor(b.y);
        if (!IsWalkable(x, y)) return false;

        float dx = b.x - a.x, dy = b.y - a.y;
        float length = (float)Math.Sqrt(dx * dx + dy * dy);
        int stepX = Math.Sign(ex - x), stepY = Math.Sign(ey - y);
        float deltaX = dx != 0f ? Math.Abs(1f / dx) : float.PositiveInfinity;
        float deltaY = dy != 0f ? Math.Abs(1f / dy) : float.PositiveInfinity;
        float nextX = x == ex ? float.PositiveInfinity : (dx > 0f ? x + 1 - a.x : a.x - x) * deltaX;
        float nextY = y == ey ? float.PositiveInfinity : (dy > 0f ? y + 1 - a.y : a.y - y) * deltaY;
        float t = 0f;

        while (x != ex || y != ey)
        {
            float cross = Math.Min(nextX, nextY);
            Add(cells[y * Width + x], (cross - t) * length, ref travel, ref worst);
            t = cross;

            bool moveX = nextX <= nextY + 1e-5f && x != ex;
            bool moveY = nextY <= nextX + 1e-5f && y != ey;
            // Passing exactly through a corner: both side cells must be open.
            if (moveX && moveY && (!IsWalkable(x + stepX, y) || !IsWalkable(x, y + stepY))) return false;

            if (moveX) { x += stepX; nextX = x == ex ? float.PositiveInfinity : nextX + deltaX; }
            if (moveY) { y += stepY; nextY = y == ey ? float.PositiveInfinity : nextY + deltaY; }
            if (!IsWalkable(x, y)) return false;
        }
        Add(cells[y * Width + x], (1f - t) * length, ref travel, ref worst);
        return true;
    }

    private void Add(TerrainType type, float length, ref float travel, ref float worst)
    {
        if (length <= 1e-4f) return;
        travel += length * cost[(int)type];
        worst = Math.Max(worst, penalty[(int)type]);
    }

    // Closest walkable cell to (cx, cy). wanted = 0 accepts any region. -1 if none.
    private int Nearest(int cx, int cy, int wanted, CancellationToken token)
    {
        int best = -1;
        long bestSqr = long.MaxValue;
        int max = Math.Max(Width, Height);

        for (int r = 0; r <= max && (long)r * r <= bestSqr; r++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = -r; i <= r; i++)
            {
                Check(i, -r);
                if (r == 0) break;
                Check(i, r);
                if (i > -r && i < r) { Check(-r, i); Check(r, i); }
            }
        }
        return best;

        void Check(int ox, int oy)
        {
            int x = cx + ox, y = cy + oy;
            if (!InBounds(x, y)) return;
            int n = y * Width + x;
            if (region[n] == 0 || (wanted != 0 && region[n] != wanted)) return;
            long sqr = (long)ox * ox + (long)oy * oy;
            if (sqr >= bestSqr) return;
            bestSqr = sqr;
            best = n;
        }
    }

    private Vector2 Centre(int n) => new Vector2(n % Width + 0.5f, n / Width + 0.5f);
    private static int Clamp(int v, int size) => v < 0 ? 0 : v >= size ? size - 1 : v;

    // Flood fill. Without corner cutting, 4-way connectivity equals 8-way reachability.
    private int[] LabelRegions()
    {
        var label = new int[cells.Length];
        var queue = new int[cells.Length];
        int id = 0;

        for (int seed = 0; seed < cells.Length; seed++)
        {
            if (label[seed] != 0 || !walkable[(int)cells[seed]]) continue;
            label[seed] = ++id;
            queue[0] = seed;
            for (int head = 0, tail = 1; head < tail; head++)
            {
                int n = queue[head], x = n % Width;
                if (x > 0) Visit(n - 1, ref tail);
                if (x < Width - 1) Visit(n + 1, ref tail);
                if (n >= Width) Visit(n - Width, ref tail);
                if (n < cells.Length - Width) Visit(n + Width, ref tail);
            }
        }
        return label;

        void Visit(int n, ref int tail)
        {
            if (label[n] != 0 || !walkable[(int)cells[n]]) return;
            label[n] = id;
            queue[tail++] = n;
        }
    }

    // Reusable buffers, so repeated searches do not allocate.
    private sealed class Search
    {
        public readonly float[] G;
        public readonly int[] Parent, State;
        public int Id, Count;
        private int[] nodes = new int[1024];
        private float[] keys = new float[1024];

        public Search(int size)
        {
            G = new float[size];
            Parent = new int[size];
            State = new int[size];
        }

        public void Begin()
        {
            Count = 0;
            if (++Id >= int.MaxValue / 2 - 1)
            {
                Array.Clear(State, 0, State.Length);
                Id = 1;
            }
        }

        public void Push(int node, float key)
        {
            if (Count == nodes.Length)
            {
                Array.Resize(ref nodes, Count * 2);
                Array.Resize(ref keys, Count * 2);
            }
            int i = Count++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (keys[p] <= key) break;
                nodes[i] = nodes[p];
                keys[i] = keys[p];
                i = p;
            }
            nodes[i] = node;
            keys[i] = key;
        }

        public int Pop()
        {
            int top = nodes[0];
            int node = nodes[--Count];
            float key = keys[Count];
            int i = 0;
            while (true)
            {
                int c = i * 2 + 1;
                if (c >= Count) break;
                if (c + 1 < Count && keys[c + 1] < keys[c]) c++;
                if (keys[c] >= key) break;
                nodes[i] = nodes[c];
                keys[i] = keys[c];
                i = c;
            }
            nodes[i] = node;
            keys[i] = key;
            return top;
        }
    }
    #endregion
}