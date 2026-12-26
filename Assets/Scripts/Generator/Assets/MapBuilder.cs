using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

// Pure data work, safe on background threads. No Unity objects in here.
public sealed class MapBuilder
{
    private readonly int width, height;
    private readonly Noise_Settings noiseSet;
    private readonly Coast_Settings coast;
    private readonly River_Settings river;
    private readonly CancellationToken token;
    private Random random; // private stream, so gameplay RNG calls can't change the map

    private readonly TerrainType[] map;
    private readonly float[] elevation;

    public MapBuilder(int width, int height, uint seed, Noise_Settings noiseSet,
        Coast_Settings coast, River_Settings river, CancellationToken token)
    {
        this.width = width;
        this.height = height;
        this.noiseSet = noiseSet;
        this.coast = coast;
        this.river = river;
        this.token = token;
        random = new Random(seed == 0 ? 1u : seed);
        map = new TerrainType[width * height];
        elevation = new float[width * height];
    }

    public TerrainType[] Build()
    {
        BuildHeights();
        bool[] sea = FillLakes();
        RemoveSmallMountains();

        // Distances measured from the sea into the land, and from the land into the sea.
        int[] fromSea = Distances(sea, true);
        int[] fromLand = Distances(sea, false);
        BlendCoast(sea, fromSea, fromLand);
        BuildRivers(sea, fromSea);
        return map;
    }

    private void BuildHeights()
    {
        float2 offset = random.NextFloat2(-1000f, 1000f);
        float2 edgeOffset = random.NextFloat2(-1000f, 1000f);

        // Uses all available cores.
        Parallel.For(0, height, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int x = 0; x < width; x++)
            {
                float2 cell = new float2(x, y);
                float sum = 0f, total = 0f, amplitude = 1f, frequency = 1f / noiseSet.Scale;
                for (int o = 0; o < noiseSet.Octaves; o++)
                {
                    sum += noise.snoise(cell * frequency + offset + o * 17.3f) * amplitude;
                    total += amplitude;
                    amplitude *= noiseSet.Persistence;
                    frequency *= noiseSet.Lacunarity;
                }
                float value = math.saturate(0.52f + sum / total * 0.6f);

                int edge = math.min(math.min(x, width - 1 - x), math.min(y, height - 1 - y));
                float jitter = noise.snoise(cell / 30f + edgeOffset) * coast.Jitter;
                value *= math.smoothstep(coast.OceanWidth,
                    coast.OceanWidth + coast.FalloffWidth, edge + jitter);
                if (edge < coast.OceanWidth) value = 0f;

                int i = y * width + x;
                elevation[i] = value;
                map[i] = value < noiseSet.WaterLevel ? TerrainType.Water
                    : value >= noiseSet.PeakLevel ? TerrainType.Peak
                    : value >= noiseSet.MountainLevel ? TerrainType.Mountain
                    : TerrainType.Plain;
            }
        });
    }

    // Water that can't reach the map border is a hole: fill it with plain.
    private bool[] FillLakes()
    {
        var sea = new bool[map.Length];
        var queue = new int[map.Length];
        int tail = 0;

        for (int i = 0; i < map.Length; i++)
            if (IsBorder(i) && map[i] == TerrainType.Water) { sea[i] = true; queue[tail++] = i; }

        for (int head = 0; head < tail; head++)
        {
            int cell = queue[head];
            for (int n = 0; n < 4; n++)
            {
                int next = Neighbour(cell, n);
                if (next < 0 || sea[next] || map[next] != TerrainType.Water) continue;
                sea[next] = true;
                queue[tail++] = next;
            }
        }

        for (int i = 0; i < map.Length; i++)
            if (map[i] == TerrainType.Water && !sea[i]) map[i] = TerrainType.Plain;
        return sea;
    }

    private void RemoveSmallMountains()
    {
        var seen = new bool[map.Length];
        var patch = new List<int>();

        for (int start = 0; start < map.Length; start++)
        {
            if (seen[start] || !IsHigh(start)) continue;
            token.ThrowIfCancellationRequested();

            patch.Clear();
            patch.Add(start);
            seen[start] = true;
            for (int head = 0; head < patch.Count; head++)
                for (int n = 0; n < 4; n++)
                {
                    int next = Neighbour(patch[head], n);
                    if (next < 0 || seen[next] || !IsHigh(next)) continue;
                    seen[next] = true;
                    patch.Add(next);
                }

            if (patch.Count < noiseSet.MinMountainPatch)
                foreach (int i in patch) map[i] = TerrainType.Plain;
        }
    }

    // Breadth-first distance from every cell where sea == source.
    private int[] Distances(bool[] sea, bool source)
    {
        token.ThrowIfCancellationRequested();
        var distance = new int[map.Length];
        var queue = new int[map.Length];
        int tail = 0;

        for (int i = 0; i < map.Length; i++)
        {
            if (sea[i] == source) queue[tail++] = i;
            else distance[i] = int.MaxValue;
        }

        for (int head = 0; head < tail; head++)
        {
            int cell = queue[head];
            for (int n = 0; n < 4; n++)
            {
                int next = Neighbour(cell, n);
                if (next < 0 || distance[next] != int.MaxValue) continue;
                distance[next] = distance[cell] + 1;
                queue[tail++] = next;
            }
        }
        return distance;
    }

    private void BlendCoast(bool[] sea, int[] fromSea, int[] fromLand)
    {
        float2 offset = random.NextFloat2(-1000f, 1000f);
        for (int i = 0; i < map.Length; i++)
        {
            float wave = noise.snoise(new float2(i % width, i / width) / 14f + offset);
            if (sea[i])
            {
                if (fromLand[i] > coast.ShallowWidth + wave * 2f) map[i] = TerrainType.DeepWater;
            }
            else if (fromSea[i] <= math.max(1f, coast.SandWidth * (1f + wave * 0.6f)))
                map[i] = TerrainType.Sand;
        }
    }

    // Each river runs from far inland to a distant coast, so it crosses much of the map.
    private void BuildRivers(bool[] sea, int[] fromSea)
    {
        var mouths = new List<int>();
        var sources = new List<int>();
        for (int i = 0; i < map.Length; i++)
        {
            if (sea[i]) continue;
            if (fromSea[i] == 1) mouths.Add(i);
            else if (fromSea[i] > coast.SandWidth + 8) sources.Add(i);
        }
        if (mouths.Count == 0 || sources.Count == 0) return;

        float minLength = math.min(width, height) * river.MinLength;
        var path = new List<float2>();
        int made = 0;

        for (int attempt = 0; attempt < river.Count * 8 && made < river.Count; attempt++)
        {
            token.ThrowIfCancellationRequested();

            float2 from = default, to = default;
            float best = -1f;
            for (int k = 0; k < 48; k++)
            {
                int s = sources[random.NextInt(sources.Count)];
                int m = mouths[random.NextInt(mouths.Count)];
                float score = math.distance(Point(s), Point(m)) + elevation[s] * minLength;
                if (score <= best) continue;
                best = score;
                from = Point(s);
                to = Point(m);
            }

            if (!Trace(from, to, sea, path) || math.distance(path[0], path[path.Count - 1]) < minLength)
                continue;
            Carve(path);
            made++;
        }
    }

    // A smooth meandering line that stops as soon as it touches the sea.
    private bool Trace(float2 from, float2 to, bool[] sea, List<float2> path)
    {
        path.Clear();
        float length = math.distance(from, to);
        if (length < 1f) return false;

        float2 direction = (to - from) / length;
        float2 side = new float2(-direction.y, direction.x);
        float phase = random.NextFloat(-1000f, 1000f);
        float amplitude = river.Meander * math.min(1f, length / 200f);
        int steps = (int)math.ceil(length * 4f);

        for (int step = 0; step <= steps; step++)
        {
            float t = step / (float)steps;
            float u = t * length / river.Wavelength + phase;
            float bend = noise.snoise(new float2(u, 0.5f)) + 0.3f * noise.snoise(new float2(u * 2.7f, 7.5f));
            float2 p = math.lerp(from, to, t) + side * (bend * amplitude * math.sin(math.PI * t));
            p = math.clamp(p, float2.zero, new float2(width - 1, height - 1));

            path.Add(p);
            int2 c = (int2)math.round(p);
            if (sea[c.y * width + c.x]) return true;
        }
        return false;
    }

    private void Carve(List<float2> path)
    {
        for (int i = 0; i < path.Count; i++)
        {
            float radius = math.lerp(river.SourceRadius, math.max(river.SourceRadius, river.MouthRadius),
                i / (float)(path.Count - 1));
            float outer = radius + river.MudBank;
            int2 min = (int2)math.floor(path[i] - outer);
            int2 max = (int2)math.ceil(path[i] + outer);

            for (int y = math.max(0, min.y); y <= math.min(height - 1, max.y); y++)
                for (int x = math.max(0, min.x); x <= math.min(width - 1, max.x); x++)
                {
                    int cell = y * width + x;
                    TerrainType type = map[cell];
                    if (type <= TerrainType.River) continue; // sea and river stay

                    float d = math.distance(new float2(x, y), path[i]);
                    if (d <= radius) map[cell] = TerrainType.River;
                    else if (d <= outer && type != TerrainType.Sand) map[cell] = TerrainType.Mud;
                }
        }
    }

    private float2 Point(int i) => new float2(i % width, i / width);
    private bool IsHigh(int i) => map[i] == TerrainType.Mountain || map[i] == TerrainType.Peak;

    private bool IsBorder(int i)
    {
        int x = i % width, y = i / width;
        return x == 0 || y == 0 || x == width - 1 || y == height - 1;
    }

    // 4-way neighbour, -1 outside the map.
    private int Neighbour(int i, int n)
    {
        switch (n)
        {
            case 0: return i % width > 0 ? i - 1 : -1;
            case 1: return i % width < width - 1 ? i + 1 : -1;
            case 2: return i >= width ? i - width : -1;
            default: return i + width < map.Length ? i + width : -1;
        }
    }
}