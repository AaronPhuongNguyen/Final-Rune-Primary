using System;
using UnityEngine;

[Serializable]
public class PawnEffect
{
    public PawnEffectConfig Configs = new PawnEffectConfig();

    #region Cache
    protected Pawn owner;
    protected float durationLeft;
    protected float currentStack;
    #endregion

    public float DurationLeft => durationLeft;
    public float Stacks => currentStack;
    public bool IsPermanent => Configs.MaxDuration <= 0f;
    public bool IsExpired => !IsPermanent && durationLeft <= 0f;

    // Sets up the effect. Overrides must call base.Apply first.
    public virtual void Apply(Pawn pawn)
    {
        owner = pawn;
        durationLeft = Configs.MaxDuration;
        currentStack = 1;
        OnStackChanged();
    }

    // Applied again: adds a stack if possible, and always refreshes the duration.
    public virtual void Reapply()
    {
        durationLeft = Configs.MaxDuration;
        if (!Configs.CanStack || currentStack >= Configs.MaxStack) return;

        currentStack++;
        OnStackChanged();
    }

    public virtual void Tick(float dt)
    {
        if (!IsPermanent) durationLeft -= dt;
    }

    public virtual void Expire() { } // undo everything here
    protected virtual void OnStackChanged() { }
}

//template for Effect
[Serializable]
public class PawnEffectConfig
{
    public bool CanStack = false;
    public int MaxStack = 1;
    public float MaxDuration; // 0 or less = permanent
}