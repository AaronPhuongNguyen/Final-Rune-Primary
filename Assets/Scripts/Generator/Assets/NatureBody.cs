using UnityEngine;

// One object in the world. Its GameObject only exists while its chunk is visible.
public sealed class NatureBody : IChunkItem
{
    public int Id { get; }
    public NatureEntry Data { get; }
    public Vector2Int Cell { get; }
    public Vector2 Position { get; }
    public bool IsRemoved { get; private set; }
    public GameObject View { get; private set; } // null while culled
    public bool IsDynamic => false;
    public float Growth { get; private set; } // 0..1, 1 = full grown
    public bool IsGrown => Growth >= 1f;

    private const int SortingBase = 10000; // keeps sorted objects above terrain and shadows

    private readonly NatureGenerator owner;
    private readonly float cellSize;

    public NatureBody(NatureGenerator owner, int id, NatureEntry data, Vector2Int cell, Vector2 position, float cellSize, float growth)
    {
        this.owner = owner;
        Id = id;
        Data = data;
        Cell = cell;
        Position = position;
        this.cellSize = cellSize;
        Growth = data.CanGrowUp ? Mathf.Clamp01(growth) : 1f;
    }

    public void Grow(float amount)
    {
        if (IsRemoved || IsGrown || amount <= 0f || !Data.CanGrowUp) return;
        // Rounded so that repeated steps reach exactly 1.
        Growth = Mathf.Min(1f, Mathf.Round((Growth + amount) * 1000f) / 1000f);
        if (View != null) Fit();
    }

    // Lower on screen = drawn in front. Use the same for characters, with the y of their feet.
    public static int SortingOrderAt(float footY) => SortingBase - Mathf.RoundToInt(footY * 10f);

    public void SetVisible(bool visible)
    {
        if (visible && !IsRemoved)
        {
            if (View != null || Data.Prefab == null) return;
            View = PoolingManager.RemoveFromPool(Data.Prefab, Position);
            View.name = string.IsNullOrEmpty(Data.Name) ? Data.Prefab.name : Data.Name;
            Transform container = owner != null ? owner.ContainerOf(Data.Type) : null;
            if (container != null) View.transform.SetParent(container, true);
            Fit();
        }
        else if (View != null)
        {
            PoolingManager.addToPool(View);
            View = null;
        }
    }

    // Sizes the view and stands its bottom on the cell, whatever the sprite's pivot is.
    private void Fit()
    {
        if (View == null || Data.Prefab == null) return;
        Renderer renderer = View.GetComponentInChildren<Renderer>();
        if (renderer == null) return;

        Transform view = View.transform;
        view.localScale = Data.Prefab.transform.localScale; // pooled objects may be resized already

        float height = renderer.bounds.size.y;
        float grown = Growth; // young objects are drawn smaller
        if (Data.Height > 0f && height > 0f)
        {
            // Same id = same size every time it reappears.
            float random = Mathf.Repeat(Id * 0.618034f, 1f) * 2f - 1f;
            float target = Data.Height * cellSize * (1f + random * Data.HeightVariation);
            view.localScale *= target * grown / height;
        }
        else view.localScale *= grown;

        float footY = Position.y - cellSize * 0.4f;
        Bounds bounds = renderer.bounds;
        view.position += new Vector3(Position.x - bounds.center.x, footY - bounds.min.y, 0f);
        renderer.sortingOrder = SortingOrderAt(footY);
    }

    // For gameplay (chopping, mining). False if it can't be destroyed.
    public bool TryDestroy() => Data.Destructible && Remove();

    // Removes it even if not destructible, and frees the cell.
    public bool Remove()
    {
        if (IsRemoved) return false;
        IsRemoved = true;
        ChunkManager.Existing?.Unregister(this);
        SetVisible(false);
        owner.Release(this);
        return true;
    }
}