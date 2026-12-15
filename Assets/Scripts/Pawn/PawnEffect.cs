using System;
using UnityEngine;

public enum PawnEffectType { Buff, Debuff }

[Serializable]
public class PawnEffect
{
    public PawnEffectConfig Configs = new PawnEffectConfig();

    #region Cache
    protected Pawn owner;
    protected float durationLeft;
    protected float currentStack;
    #endregion

    public virtual bool IsCrowdControl => false;
    public bool IsDebuff => Configs.Type == PawnEffectType.Debuff;
    public float DurationScale { get; set; } = 1f; // set by Pawn (CC resistance)
    public float DurationLeft => durationLeft;
    public float Stacks => currentStack;
    public bool IsPermanent => Configs.MaxDuration <= 0f;
    public bool IsExpired => !IsPermanent && durationLeft <= 0f;

    // Sets up the effect. Overrides must call base.Apply first.
    public virtual void Apply(Pawn pawn)
    {
        owner = pawn;
        durationLeft = Configs.MaxDuration * DurationScale;
        currentStack = 1;
        OnStackChanged();
    }

    // Applied again: adds a stack if possible, and always refreshes the duration.
    public virtual void Reapply()
    {
        durationLeft = Mathf.Max(durationLeft, Configs.MaxDuration * DurationScale);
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
    public PawnEffectType Type = PawnEffectType.Buff;
    public bool CanStack = false;
    public int MaxStack = 1;
    public float MaxDuration; // 0 or less = permanent
}