using System;
using UnityEngine;

// Base data shared by all heroes. Inherit it to add hero specific values.
[CreateAssetMenu(fileName = "DefaultTemplate", menuName = "Template/Pawn")]
public class PawnTemplate : ScriptableObject
{
    public PawnAttribute Attributes = new PawnAttribute();

    [Header("Kit")]
    public SkillData BasicAttack = new SkillData { Cooldown = 1f, AtkScaling = 1f, EnergyPerHit = 3f };
    public SkillData HeavyAttack = new SkillData { Cooldown = 3f, AtkScaling = 1.25f, EnergyPerHit = 5f };
    public SkillData NormalSkill = new SkillData
    { Cooldown = 12f, FlatDamage = 15f, AtkScaling = 2.4f, EnergyOnCast = 5f, EnergyPerHit = 8f };
    public SkillData BurstSkill = new SkillData
    { Cooldown = 20f, FlatDamage = 25f, AtkScaling = 3f, EnergyCost = 60f };

    // Null for actions without data (Dash, Interact). Override to add more.
    public virtual SkillData GetSkill(PawnAction action) => action switch
    {
        PawnAction.BasicAttack => BasicAttack,
        PawnAction.HeavyAttack => HeavyAttack,
        PawnAction.NormalSkill => NormalSkill,
        PawnAction.BurstSkill => BurstSkill,
        _ => null
    };
}

[Serializable]
public class SkillData
{
    [Min(0f)] public float Cooldown;

    [Header("Damage = Flat + ATK x Scaling")]
    public float FlatDamage;
    public float AtkScaling; // 1 = 100% ATK
    public DamageType DamageType = DamageType.Physical;

    [Header("Energy")]
    [Min(0f)] public float EnergyCost;   // needed to cast
    [Min(0f)] public float EnergyOnCast; // gained on every cast
    [Min(0f)] public float EnergyPerHit; // gained for each enemy hit

    public float GetDamage(float atk) => FlatDamage + atk * AtkScaling;
}