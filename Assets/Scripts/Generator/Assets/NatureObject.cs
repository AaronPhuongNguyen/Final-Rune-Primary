using System;

public enum NatureType { Mineral, Vegetation }
public enum NatureKind : byte { Tree, Grass, Bush, Stone, IronOre }

// Pure logic: no Unity objects, safe to create on a background thread.
public abstract class NatureObject
{
    public const int MaxHardness = 5;

    public abstract NatureKind Kind { get; }
    public abstract NatureType Type { get; }
    public virtual bool BlocksMovement => false;

    public int Hardness { get; private set; }
    public float MaxHealth { get; private set; }
    public float Health { get; private set; }
    public bool IsDestroyed => Health <= 0f;

    public event Action<NatureObject, float> Damaged; // object, damage dealt
    public event Action<NatureObject> Destroyed;

    public void Setup(float maxHealth, int hardness)
    {
        MaxHealth = Health = Math.Max(1f, maxHealth);
        Hardness = Math.Min(MaxHardness, Math.Max(0, hardness));
    }

    // A tool weaker than the hardness does nothing. Returns the damage dealt.
    public float Damage(float amount, int toolTier)
    {
        if (IsDestroyed || amount <= 0f || toolTier < Hardness) return 0f;

        float dealt = Math.Min(amount, Health);
        Health -= dealt;
        Damaged?.Invoke(this, dealt);
        if (IsDestroyed) Destroyed?.Invoke(this);
        return dealt;
    }

    public static NatureObject Create(NatureKind kind)
    {
        switch (kind)
        {
            case NatureKind.Tree: return new TreeNature();
            case NatureKind.Grass: return new GrassNature();
            case NatureKind.Bush: return new BushNature();
            case NatureKind.Stone: return new StoneNature();
            case NatureKind.IronOre: return new IronOreNature();
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }
}

public abstract class VegetationNature : NatureObject
{
    public override NatureType Type => NatureType.Vegetation;
}

public abstract class MineralNature : NatureObject
{
    public override NatureType Type => NatureType.Mineral;
    public override bool BlocksMovement => true;
}

// "Nature" suffix avoids a clash with UnityEngine.Tree.
public sealed class TreeNature : VegetationNature
{
    public override NatureKind Kind => NatureKind.Tree;
    public override bool BlocksMovement => true;
}

public sealed class GrassNature : VegetationNature
{
    public override NatureKind Kind => NatureKind.Grass;
}

public sealed class BushNature : VegetationNature
{
    public override NatureKind Kind => NatureKind.Bush;
}

public sealed class StoneNature : MineralNature
{
    public override NatureKind Kind => NatureKind.Stone;
}

public sealed class IronOreNature : MineralNature
{
    public override NatureKind Kind => NatureKind.IronOre;
}