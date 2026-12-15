using System;
using UnityEngine;

// Only what is unique to Nolan. Everything shared is in PawnTemplate.
// Normal Skill and Burst Skill damage numbers are the NormalSkill and BurstSkill entries below.
[CreateAssetMenu(menuName = "Template/Nolan", fileName = "NolanTemplate")]
public class NolanTemplate : PawnTemplate
{
    [Serializable]
    public class PassiveData        // Core Passive: Lifesteal after casting Normal or Burst Skill
    {
        [Min(1)] public int MaxStacks = 2;
        [Tooltip("Physical Lifesteal for each stack. 0.2 = 20%.")]
        [Range(0f, 1f)] public float LifestealPerStack = 0.2f;
        [Tooltip("Every cast refreshes the time of all stacks.")]
        [Min(0f)] public float Duration = 10f;
    }

    [Serializable]
    public class SpeedBuffData      // Normal Skill
    {
        [Tooltip("Total Speed bonus. 0.3 = 30%.")]
        [Min(0f)] public float SpeedBonus = 0.3f;
        [Min(0f)] public float Duration = 6f;
        [Tooltip("The next Basic Attack deals this on top: Flat + ATK x Scaling.")]
        public SkillData EmpoweredStrike = new SkillData
        { FlatDamage = 30f, AtkScaling = 0.4f, DamageType = DamageType.Physical };
    }

    [Serializable]
    public class LeapData           // Burst Skill, movement
    {
        [Tooltip("The furthest the leap goes, also used when there is no target.")]
        [Min(0f)] public float Distance = 6f;
        [Min(0.02f)] public float Time = 0.25f;
    }

    [Serializable]
    public class EnhancedData       // Burst Skill, enhanced form
    {
        [Min(0f)] public float Duration = 6f;
        [Tooltip("Every damage dealt also deals this part of the target's max HP as True Damage. 0.03 = 3%.")]
        [Range(0f, 1f)] public float TrueDamagePercent = 0.03f;
    }

    [Header("Nolan's Passive")]
    public PassiveData CorePassive = new();

    [Header("Nolan's Normal Skill")]
    public SpeedBuffData SpeedBuff = new();

    [Header("Nolan's Burst Skill")]
    public LeapData Leap = new();
    public EnhancedData Enhanced = new();

    // Defaults of a new asset. An asset you already made keeps its saved numbers.
    public NolanTemplate()
    {
        NormalSkill = new SkillData { Cooldown = 10f, EnergyOnCast = 5f };
        BurstSkill = new SkillData
        {
            Cooldown = 20f,
            FlatDamage = 60f,
            AtkScaling = 1.25f,
            DamageType = DamageType.True,
            EnergyCost = 60f
        };
    }
}