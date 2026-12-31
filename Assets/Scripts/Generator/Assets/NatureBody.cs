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

    private readonly NatureGenerator owner;

    public NatureBody(NatureGenerator owner, int id, NatureEntry data, Vector2Int cell, Vector2 position)
    {
        this.owner = owner;
        Id = id;
        Data = data;
        Cell = cell;
        Position = position;
    }

    public void SetVisible(bool visible)
    {
        if (visible && !IsRemoved)
        {
            if (View == null) View = PoolingManager.RemoveFromPool(Data.Prefab, Position);
        }
        else if (View != null)
        {
            PoolingManager.addToPool(View);
            View = null;
        }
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