using System;
using UnityEngine;

[Serializable]
public class PawnAttribute
{
    #region Main Attributes - Adjust in Inspector
    [Header("Current Status")]
    public float CurrentHP;
    public float CurrentHP_Perc => CurrentHP / HP_Max;
    public float LostHP => HP_Max - CurrentHP;
    public bool IsAlive => CurrentHP > 0;

    [Header("Base Status")]
    public float BaseHP = 50f;
    public float BaseATK = 5f;
    public float BaseDEF = 0f;
    public float BaseMDEF = 0f;
    public float BaseSpeed = 4f;
    #endregion

    #region Accessable Value
    public float HP_Max => CalculateFinalValue(BaseHP, HP_Ampl);
    public float ATK => CalculateFinalValue(BaseATK, ATK_Ampl);
    public float DEF => CalculateFinalValue(BaseDEF, DEF_Ampl);
    public float MDEF => CalculateFinalValue(BaseMDEF, MDEF_Ampl);
    public float Speed => CalculateFinalValue(BaseSpeed, Speed_Ampl);

    public CombatEvent OnTakeDamage, OnDealDamage;
    public Action OnDamageTaken, OnHealed;
    #endregion

    #region Hidden
    [HideInInspector] public AttributeAmplification HP_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification ATK_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification DEF_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification MDEF_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification Speed_Ampl = new AttributeAmplification();
    #endregion

    #region Functions
    private float CalculateFinalValue(float Base, AttributeAmplification aa)
        => (Base + aa.FlatBonus + (Base * aa.PercentBonus)) * (1 + aa.TotalBonus);

    public void DecreaseHP(float v)
    {
        OnDamageTaken?.Invoke();
        if (!IsAlive || v <= 0) return;
        CurrentHP = Mathf.Max(CurrentHP - v, 0);
    }
    public void IncreaseHP(float v)
    {
        OnHealed?.Invoke();
        if (!IsAlive || v <= 0) return;
        CurrentHP = Mathf.Min(CurrentHP + v, HP_Max);
    }
    #endregion

    #region Lifecycle Helpers
    // Call when the pawn enters the game (also works for pooled pawns).
    public void Spawn()
    {
        ResetBonuses();
        CurrentHP = HP_Max;
    }

    // Call when the pawn leaves the game or returns to the pool.
    public void Despawn()
    {
        CurrentHP = 0;
        ClearEvents();
    }

    // Call after HP bonuses change, so CurrentHP never exceeds HP_Max.
    public void Refresh()
    {
        CurrentHP = Mathf.Clamp(CurrentHP, 0, HP_Max);
    }

    public void ResetBonuses()
    {
        HP_Ampl = new AttributeAmplification();
        ATK_Ampl = new AttributeAmplification();
        DEF_Ampl = new AttributeAmplification();
        MDEF_Ampl = new AttributeAmplification();
        Speed_Ampl = new AttributeAmplification();
    }

    public void ClearEvents()
    {
        OnTakeDamage = null;
        OnDealDamage = null;
        OnDamageTaken = null;
        OnHealed = null;
    }

    // Copies stats and bonuses, but not event listeners.
    public PawnAttribute Clone()
    {
        var copy = (PawnAttribute)MemberwiseClone();
        copy.HP_Ampl = HP_Ampl.Clone();
        copy.ATK_Ampl = ATK_Ampl.Clone();
        copy.DEF_Ampl = DEF_Ampl.Clone();
        copy.MDEF_Ampl = MDEF_Ampl.Clone();
        copy.Speed_Ampl = Speed_Ampl.Clone();
        copy.ClearEvents();
        return copy;
    }
    #endregion
}

[Serializable]
public class AttributeAmplification
{
    public float FlatBonus = 0f;
    public float PercentBonus = 0f;
    public float TotalBonus = 0f;
    public AttributeAmplification Clone() => (AttributeAmplification)MemberwiseClone();
}