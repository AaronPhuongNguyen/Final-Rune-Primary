using System;
using UnityEngine;

[Serializable]
public class PawnAttribute
{
    #region Main Attributes - Adjust in Inspector
    [Header("Current Status")]
    public float CurrentHP;
    public float CurrentHP_Perc => HP_Max > 0f ? CurrentHP / HP_Max : 0f;
    public float LostHP => HP_Max - CurrentHP;
    public float CurrentShield;
    public bool IsAlive => CurrentHP > 0;
    public bool IsInvincible = false; // refuses damage
    public bool IsIronBody = false;   // refuses crowd control
    public bool CanCrit = true;

    [Header("Base Status")]
    public float BaseHP = 200f;
    public float BaseATK = 10f;
    public float BaseDEF = 5f;
    public float BaseMDEF = 5f;
    public float BaseSpeed = 6f;
    #endregion

    #region Advanced Base Values - set by code only
    [NonSerialized] public float BaseCritRate = 0.05f;
    [NonSerialized] public float BaseCritDamage = 1.5f;
    [NonSerialized] public float BasePhysicalPen_Percent = 0f;
    [NonSerialized] public float BasePhysicalPen_Flat = 0f;
    [NonSerialized] public float BaseMagicalPen_Percent = 0f;
    [NonSerialized] public float BaseMagicalPen_Flat = 0f;
    [NonSerialized] public float BaseCooldownReduction = 0f;
    [NonSerialized] public float BaseHealingEfficiency = 0f;
    [NonSerialized] public float BaseShieldingEfficiency = 0f;
    [NonSerialized] public float BaseEnergyRegenEfficiency = 0f;
    [NonSerialized] public float BaseAttackSpeed = 0f;
    [NonSerialized] public float BaseCCResistance = 0f;
    [NonSerialized] public float BasePhysicalLifesteal = 0f;
    [NonSerialized] public float BaseMagicalLifesteal = 0f;
    [NonSerialized] public float BasePhysicalDamageBonus = 0f;
    [NonSerialized] public float BaseMagicalDamageBonus = 0f;
    [NonSerialized] public float BaseDamageBonus = 0f;
    [NonSerialized] public float BasePhysicalResistance = 0f;
    [NonSerialized] public float BaseMagicalResistance = 0f;
    [NonSerialized] public float BaseDamageReduction = 0f;

    public const float MaxEnergy = 100f;
    [NonSerialized] public float CurrentEnergy;
    [NonSerialized] public Transform Body; // where heal popups appear, set by the owner
    #endregion

    #region Accessable Value
    #region Basic
    public float HP_Max => CalculateFinalValue(BaseHP, HP_Ampl);
    public float ATK => CalculateFinalValue(BaseATK, ATK_Ampl);
    public float DEF => CalculateFinalValue(BaseDEF, DEF_Ampl);
    public float MDEF => CalculateFinalValue(BaseMDEF, MDEF_Ampl);
    public float Speed => CalculateFinalValue(BaseSpeed, Speed_Ampl);
    #endregion

    #region Advanced
    // Ratios: 0.1 = 10%. Buff zero-base stats with FlatBonus, PercentBonus of 0 is 0.

    // Critical
    public float CritRate => CanCrit? CalculateFinalValue( BaseCritRate, CritRate_Ampl) : 0; // 0.05 = 5% chance
    public float CritDamage => CalculateFinalValue(BaseCritDamage, CritDamage_Ampl); // damage multiplier on crit

    // Penetration
    public float PhysicalPen_Percent => CalculateFinalValue(BasePhysicalPen_Percent, PhysicalPen_Percent_Ampl); // 0.2 = ignore 20% DEF
    public float PhysicalPen_Flat => CalculateFinalValue(BasePhysicalPen_Flat, PhysicalPen_Flat_Ampl); // ignore this much DEF
    public float MagicalPen_Percent => CalculateFinalValue(BaseMagicalPen_Percent, MagicalPen_Percent_Ampl);
    public float MagicalPen_Flat => CalculateFinalValue(BaseMagicalPen_Flat, MagicalPen_Flat_Ampl);

    // Utility
    public float CooldownReduction => CalculateFinalValue(BaseCooldownReduction, CooldownReduction_Ampl); // 0.2 = 20% shorter
    public float HealingEfficiency => CalculateFinalValue(BaseHealingEfficiency, HealingEfficiency_Ampl); // bonus to healing given
    public float ShieldingEfficiency => CalculateFinalValue(BaseShieldingEfficiency, ShieldingEfficiency_Ampl); // bonus to shields given
    public float EnergyRegenEfficiency => CalculateFinalValue(BaseEnergyRegenEfficiency, EnergyRegenEfficiency_Ampl); // bonus to energy gained
    public float AttackSpeed => CalculateFinalValue(BaseAttackSpeed, AttackSpeed_Ampl); // 0.3 = Basic and Heavy are 30% faster
    public float CCResistance => CalculateFinalValue(BaseCCResistance, CCResistance_Ampl); // 1 = immune

    // Lifesteal
    public float PhysicalLifesteal => CalculateFinalValue(BasePhysicalLifesteal, PhysicalLifesteal_Ampl);
    public float MagicalLifesteal => CalculateFinalValue(BaseMagicalLifesteal, MagicalLifesteal_Ampl);

    // Damage Bonus
    public float PhysicalDamageBonus => CalculateFinalValue(BasePhysicalDamageBonus, PhysicalDamageBonus_Ampl);
    public float MagicalDamageBonus => CalculateFinalValue(BaseMagicalDamageBonus, MagicalDamageBonus_Ampl);
    public float DamageBonus => CalculateFinalValue(BaseDamageBonus, DamageBonus_Ampl); // all types

    // Damage Reduction
    public float PhysicalResistance => CalculateFinalValue(BasePhysicalResistance, PhysicalResistance_Ampl);
    public float MagicalResistance => CalculateFinalValue(BaseMagicalResistance, MagicalResistance_Ampl);
    public float DamageReduction => CalculateFinalValue(BaseDamageReduction, DamageReduction_Ampl); // all types
    #endregion

    public CombatEvent OnTakeDamage, OnDealDamage;
    public Action OnDamageTaken, OnHealed;
    #endregion

    #region Hidden
    [HideInInspector] public AttributeAmplification HP_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification ATK_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification DEF_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification MDEF_Ampl = new AttributeAmplification();
    [HideInInspector] public AttributeAmplification Speed_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification CritRate_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification CritDamage_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification PhysicalPen_Percent_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification PhysicalPen_Flat_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification MagicalPen_Percent_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification MagicalPen_Flat_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification CooldownReduction_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification HealingEfficiency_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification ShieldingEfficiency_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification EnergyRegenEfficiency_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification AttackSpeed_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification CCResistance_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification PhysicalLifesteal_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification MagicalLifesteal_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification PhysicalDamageBonus_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification MagicalDamageBonus_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification DamageBonus_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification PhysicalResistance_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification MagicalResistance_Ampl = new AttributeAmplification();
    [NonSerialized] public AttributeAmplification DamageReduction_Ampl = new AttributeAmplification();
    #endregion

    #region Functions
    private float CalculateFinalValue(float Base, AttributeAmplification aa)
        => (Base + aa.FlatBonus + (Base * aa.PercentBonus)) * (1 + aa.TotalBonus);

    // Damage from attacks: the shield absorbs first. Returns how much was really lost.
    public float TakeDamage(float v)
    {
        if (!IsAlive || IsInvincible || v <= 0) return 0f;

        float absorbed = Mathf.Min(CurrentShield, v);
        CurrentShield -= absorbed;

        float lost = Mathf.Min(CurrentHP, v - absorbed);
        DecreaseHP(lost);
        return absorbed + lost;
    }

    // Goes straight to HP, ignoring the shield.
    public void DecreaseHP(float v)
    {
        if (!IsAlive || IsInvincible || v <= 0) return;
        CurrentHP = Mathf.Max(CurrentHP - v, 0);
        OnDamageTaken?.Invoke();
    }

    public void IncreaseHP(float v)
    {
        if (!IsAlive || v <= 0) return;
        CurrentHP = Mathf.Min(CurrentHP + v, HP_Max);
        OnHealed?.Invoke();
    }

    public void IncreaseShield(float v)
    {
        if (IsAlive && v > 0) CurrentShield += v;
    }

    public void DecreaseShield(float v)
    {
        if (v > 0) CurrentShield = Mathf.Max(CurrentShield - v, 0f);
    }

    public void GainEnergy(float v)
    {
        if (IsAlive && v > 0)
            CurrentEnergy = Mathf.Min(CurrentEnergy + v * (1f + EnergyRegenEfficiency), MaxEnergy);
    }

    public bool TrySpendEnergy(float v)
    {
        if (CurrentEnergy < v) return false;
        CurrentEnergy -= v;
        return true;
    }
    #endregion

    #region Lifecycle Helpers
    // Call when the pawn enters the game (also works for pooled pawns).
    public void Spawn()
    {
        ResetBonuses();
        CurrentHP = HP_Max;
        CurrentShield = CurrentEnergy = 0f;
    }

    // Call when the pawn leaves the game or returns to the pool.
    public void Despawn()
    {
        CurrentHP = CurrentShield = 0f;
        Body = null;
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
        CritRate_Ampl = new AttributeAmplification();
        CritDamage_Ampl = new AttributeAmplification();
        PhysicalPen_Percent_Ampl = new AttributeAmplification();
        PhysicalPen_Flat_Ampl = new AttributeAmplification();
        MagicalPen_Percent_Ampl = new AttributeAmplification();
        MagicalPen_Flat_Ampl = new AttributeAmplification();
        CooldownReduction_Ampl = new AttributeAmplification();
        HealingEfficiency_Ampl = new AttributeAmplification();
        ShieldingEfficiency_Ampl = new AttributeAmplification();
        EnergyRegenEfficiency_Ampl = new AttributeAmplification();
        AttackSpeed_Ampl = new AttributeAmplification();
        CCResistance_Ampl = new AttributeAmplification();
        PhysicalLifesteal_Ampl = new AttributeAmplification();
        MagicalLifesteal_Ampl = new AttributeAmplification();
        PhysicalDamageBonus_Ampl = new AttributeAmplification();
        MagicalDamageBonus_Ampl = new AttributeAmplification();
        DamageBonus_Ampl = new AttributeAmplification();
        PhysicalResistance_Ampl = new AttributeAmplification();
        MagicalResistance_Ampl = new AttributeAmplification();
        DamageReduction_Ampl = new AttributeAmplification();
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
        copy.CritRate_Ampl = CritRate_Ampl.Clone();
        copy.CritDamage_Ampl = CritDamage_Ampl.Clone();
        copy.PhysicalPen_Percent_Ampl = PhysicalPen_Percent_Ampl.Clone();
        copy.PhysicalPen_Flat_Ampl = PhysicalPen_Flat_Ampl.Clone();
        copy.MagicalPen_Percent_Ampl = MagicalPen_Percent_Ampl.Clone();
        copy.MagicalPen_Flat_Ampl = MagicalPen_Flat_Ampl.Clone();
        copy.CooldownReduction_Ampl = CooldownReduction_Ampl.Clone();
        copy.HealingEfficiency_Ampl = HealingEfficiency_Ampl.Clone();
        copy.ShieldingEfficiency_Ampl = ShieldingEfficiency_Ampl.Clone();
        copy.EnergyRegenEfficiency_Ampl = EnergyRegenEfficiency_Ampl.Clone();
        copy.AttackSpeed_Ampl = AttackSpeed_Ampl.Clone();
        copy.CCResistance_Ampl = CCResistance_Ampl.Clone();
        copy.PhysicalLifesteal_Ampl = PhysicalLifesteal_Ampl.Clone();
        copy.MagicalLifesteal_Ampl = MagicalLifesteal_Ampl.Clone();
        copy.PhysicalDamageBonus_Ampl = PhysicalDamageBonus_Ampl.Clone();
        copy.MagicalDamageBonus_Ampl = MagicalDamageBonus_Ampl.Clone();
        copy.DamageBonus_Ampl = DamageBonus_Ampl.Clone();
        copy.PhysicalResistance_Ampl = PhysicalResistance_Ampl.Clone();
        copy.MagicalResistance_Ampl = MagicalResistance_Ampl.Clone();
        copy.DamageReduction_Ampl = DamageReduction_Ampl.Clone();
        copy.Body = null;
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