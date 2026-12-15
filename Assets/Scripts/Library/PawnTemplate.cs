using System;
using UnityEngine;

// Base data shared by all heroes. Inherit it to add hero specific values.
[CreateAssetMenu(fileName = "DefaultTemplate", menuName = "Template/Pawn")]
public class PawnTemplate : ScriptableObject
{
    public PawnAttribute Attributes = new PawnAttribute();

    [Header("Kit")]
    public SkillData BasicAttack = new SkillData { Cooldown = 0.2f, AtkScaling = 1f, EnergyPerHit = 3f };
    public SkillData HeavyAttack = new SkillData
    { Cooldown = 1f, AtkScaling = 1.25f, EnergyPerHit = 5f, StaminaCost = 40f };
    public SkillData NormalSkill = new SkillData
    { Cooldown = 12f, FlatDamage = 15f, AtkScaling = 2.4f, EnergyOnCast = 5f, EnergyPerHit = 8f };
    public SkillData BurstSkill = new SkillData
    { Cooldown = 25f, FlatDamage = 25f, AtkScaling = 3f, EnergyCost = 60f };

    [Header("Stamina, Dash & Sprint")]
    public StaminaData Stamina = new StaminaData();
    public DashData Dash = new DashData();
    public SprintData Sprint = new SprintData();

    [Header("Hit Feel")]
    public FeelData Feel = new FeelData();

    [Header("Animation")]
    public AnimData Anim = new AnimData();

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

    [Header("Stamina")]
    [Min(0f)] public float StaminaCost;  // needed to cast

    [Header("Timing (used when the animation does not drive the action)")]
    [Tooltip("Seconds from arriving at the target to the hit.")]
    [Min(0f)] public float HitDelay;
    [Tooltip("Seconds the pawn stays casting after arriving.")]
    [Min(0f)] public float Duration;

    public float GetDamage(float atk) => FlatDamage + atk * AtkScaling;
}

[Serializable]
public class StaminaData
{
    [Min(0f)] public float Max = 100f;
    [Tooltip("Seconds to restore from 0 to Max.")]
    [Min(0.01f)] public float FullRestoreTime = 5f;
}

[Serializable]
public class DashData
{
    [Tooltip("Distance covered at Reference Speed.")]
    [Min(0f)] public float Range = 3f;
    [Tooltip("Move speed that gives exactly Range.")]
    [Min(0.01f)] public float ReferenceSpeed = 6f;
    [Tooltip("How long the slide takes.")]
    [Min(0.02f)] public float Duration = 0.15f;
    [Min(0f)] public float StaminaCost = 30f;
    [Tooltip("Dashes allowed back to back.")]
    [Min(1)] public int MaxChain = 2;
    [Tooltip("Wait after a full chain. A shorter chain also resets after this long.")]
    [Min(0f)] public float ChainCooldown = 0.5f;
    [Tooltip("Invincible for this long from the start of the dash.")]
    [Min(0f)] public float IFrameTime = 0.3f;
}

[Serializable]
public class SprintData
{
    [Tooltip("How long the dash key is held before sprinting starts.")]
    [Min(0f)] public float HoldTime = 0.5f;
    [Min(0f)] public float StaminaPerSecond = 20f;
    [Tooltip("0.4 = 40% faster.")]
    [Min(0f)] public float SpeedBonus = 0.4f;
}

[Serializable]
public class AnimData
{
    [Tooltip("On: hits and the end of an action wait for the Animation Events AnimHit and AnimEnd. Off: SkillData timings are used.")]
    public bool DrivenByAnimation = false;
    [Tooltip("Frees the pawn if an animation never calls AnimEnd.")]
    [Min(0.1f)] public float Timeout = 3f;
}

[Serializable]
public class FeelData
{
    [Header("Basic Attack shake, passed to CameraManager.Shake in this order")]
    public float BasicShakeFirst = 0.04f;
    public float BasicShakeSecond = 0.08f;

    [Header("Impact Weight")]
    public EffectWeight HeavyImpact = EffectWeight.Light;
    public EffectWeight NormalSkillImpact = EffectWeight.Medium;
    public EffectWeight BurstSkillImpact = EffectWeight.Heavy;

    [Header("Camera")]
    [Min(0f)] public float BurstCameraLag = 0.25f;
}