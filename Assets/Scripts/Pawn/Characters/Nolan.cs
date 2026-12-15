using System;
using UnityEngine;

public class Nolan : Pawn
{
    // All tuning lives in NolanTemplate. A template of another type falls back to the defaults.
    private NolanTemplate wrongTypeFallback;
    private NolanTemplate Data
    {
        get
        {
            NolanTemplate data = TemplateAs<NolanTemplate>();
            if (data != null) return data;
            if (wrongTypeFallback == null) wrongTypeFallback = ScriptableObject.CreateInstance<NolanTemplate>();
            return wrongTypeFallback;
        }
    }

    protected override PawnTemplate CreateFallbackKit() => ScriptableObject.CreateInstance<NolanTemplate>();

    #region State (for UI and VFX)
    public int LifestealStacks { get; private set; }
    public float LifestealTimeLeft => TimeLeft(lifestealEndsAt, LifestealStacks > 0);

    public bool HasSpeedBuff => speedOn;
    public float SpeedBuffTimeLeft => TimeLeft(speedEndsAt, speedOn);
    public bool IsEmpowered => empoweredReady; // the next Basic Attack is empowered

    public bool HasAttackSpeedBuff => attackSpeedOn;
    public float AttackSpeedTimeLeft => TimeLeft(attackSpeedEndsAt, attackSpeedOn);

    public bool IsEnhanced { get; private set; }
    public float EnhancedTimeLeft => TimeLeft(enhancedEndsAt, IsEnhanced);
    public event Action<bool> EnhancedChanged; // true when the form starts, false when it ends

    private float lifestealEndsAt, speedEndsAt, attackSpeedEndsAt, enhancedEndsAt;
    private float lifestealApplied, speedApplied, attackSpeedApplied;
    private bool speedOn, attackSpeedOn, empoweredReady, applyingBonus;

    private static float TimeLeft(float endsAt, bool active)
        => active ? Mathf.Max(0f, endsAt - Time.time) : 0f;
    #endregion

    #region Unity
    protected override void OnEnable()
    {
        base.OnEnable(); // Spawn() resets every bonus

        BasicAttackDeployed += BasicAttack;
        NormalSkillDeployed += NormalSkill;
        BurstSkillDeployed += BurstSkill;
        Died += EndAllBuffs;
        attribute.OnDealDamage += EnhancedProc;
    }

    protected override void OnDisable()
    {
        BasicAttackDeployed -= BasicAttack;
        NormalSkillDeployed -= NormalSkill;
        BurstSkillDeployed -= BurstSkill;
        Died -= EndAllBuffs;
        attribute.OnDealDamage -= EnhancedProc;

        EndAllBuffs(); // before the base, while the attribute is still valid
        base.OnDisable();
    }

    public override void Tick(float dt)
    {
        base.Tick(dt);

        float now = Time.time;
        if (speedOn && now >= speedEndsAt) EndSpeedBuff();
        if (attackSpeedOn && now >= attackSpeedEndsAt) EndAttackSpeedBuff();
        if (LifestealStacks > 0 && now >= lifestealEndsAt) EndLifesteal();
        if (IsEnhanced && now >= enhancedEndsAt) EndEnhanced();
    }
    #endregion

    #region Kit
    // Every hit below runs on the hit frame: AnimHit from the animation, or the SkillData timing.

    // Basic Attack: unchanged, but it carries the Normal Skill's extra damage when empowered.
    private void BasicAttack()
    {
        bool empowered = empoweredReady; // decided the moment it is deployed

        bool started = Perform(PawnAction.BasicAttack, target =>
        {
            if (!Strike(PawnAction.BasicAttack, target)) return;
            CameraManager.Shake(Kit.Feel.BasicShakeFirst, Kit.Feel.BasicShakeSecond);
            if (empowered) EmpoweredStrike(target);
        });

        if (started && empowered) ConvertSpeedToAttackSpeed();
    }

    // Heavy Attack is the shared one from Pawn, with no Nolan logic.

    // Normal Skill: Total Speed up, and the next Basic Attack is empowered.
    private void NormalSkill()
    {
        PerformInPlace(PawnAction.NormalSkill, () =>
        {
            StartSpeedBuff();
            GrantLifesteal();
        });
    }

    // Burst Skill: leap to the target and strike it. Then the enhanced form begins.
    private void BurstSkill()
    {
        NolanTemplate.LeapData leap = Data.Leap;

        bool started = Perform(PawnAction.BurstSkill, target =>
        {
            // The strike comes first, so it does not trigger the enhanced form's own bonus.
            if (Strike(PawnAction.BurstSkill, target)) CameraManager.Impact(Kit.Feel.BurstSkillImpact);
            StartEnhanced();
            GrantLifesteal();
        }, whiffDistance: leap.Distance, approachSeconds: leap.Time, maxTravel: leap.Distance);

        if (started) CameraManager.FakeLagForSeconds(Kit.Feel.BurstCameraLag); // camera trails behind the leap
    }
    #endregion

    #region Normal Skill buffs
    private void StartSpeedBuff()
    {
        EndSpeedBuff(); // a recast replaces the old buff
        EndAttackSpeedBuff();

        speedApplied = Data.SpeedBuff.SpeedBonus;
        attribute.Speed_Ampl.TotalBonus += speedApplied;
        speedEndsAt = Time.time + Data.SpeedBuff.Duration;
        speedOn = true;
        empoweredReady = true;
    }

    // The Speed bonus turns into the same Attack Speed bonus and keeps its remaining time.
    private void ConvertSpeedToAttackSpeed()
    {
        if (!speedOn) return;

        float amount = speedApplied;
        float endsAt = speedEndsAt;
        EndSpeedBuff();
        EndAttackSpeedBuff();

        attackSpeedApplied = amount;
        attribute.AttackSpeed_Ampl.FlatBonus += amount; // base is 0, so it is a flat bonus
        attackSpeedEndsAt = endsAt;
        attackSpeedOn = true;
    }

    private void EmpoweredStrike(Collider2D target)
    {
        SkillData extra = Data.SpeedBuff.EmpoweredStrike;
        PawnAttribute victim = target.GetComponentInParent<Hurtbox>()?.GetAttribute();
        AttackCaster.Caster(attribute, victim, extra.GetDamage(attribute.ATK), extra.DamageType,
            target.bounds.center);
    }

    private void EndSpeedBuff()
    {
        if (!speedOn) return;
        attribute.Speed_Ampl.TotalBonus -= speedApplied;
        speedApplied = 0f;
        speedOn = false;
        empoweredReady = false;
    }

    private void EndAttackSpeedBuff()
    {
        if (!attackSpeedOn) return;
        attribute.AttackSpeed_Ampl.FlatBonus -= attackSpeedApplied;
        attackSpeedApplied = 0f;
        attackSpeedOn = false;
    }
    #endregion

    #region Core Passive: Lifesteal
    // Called by Normal and Burst Skill. Adds a stack and refreshes the time of all stacks.
    private void GrantLifesteal()
    {
        NolanTemplate.PassiveData passive = Data.CorePassive;
        LifestealStacks = Mathf.Min(LifestealStacks + 1, passive.MaxStacks);

        float total = LifestealStacks * passive.LifestealPerStack;
        attribute.PhysicalLifesteal_Ampl.FlatBonus += total - lifestealApplied; // base is 0
        lifestealApplied = total;
        lifestealEndsAt = Time.time + passive.Duration;

        TriggerCorePassive();
    }

    private void EndLifesteal()
    {
        attribute.PhysicalLifesteal_Ampl.FlatBonus -= lifestealApplied;
        lifestealApplied = 0f;
        LifestealStacks = 0;
    }
    #endregion

    #region Enhanced form
    private void StartEnhanced()
    {
        enhancedEndsAt = Time.time + Data.Enhanced.Duration; // a recast refreshes it
        if (IsEnhanced) return;

        IsEnhanced = true;
        EnhancedChanged?.Invoke(true);
    }

    private void EndEnhanced()
    {
        if (!IsEnhanced) return;

        IsEnhanced = false;
        EnhancedChanged?.Invoke(false);
    }

    // Every damage Nolan deals, any type, adds True Damage of the target's max HP.
    private void EnhancedProc(ref DamageResult result)
    {
        if (!IsEnhanced || applyingBonus || result.Victim == null) return;

        float bonus = result.Victim.HP_Max * Data.Enhanced.TrueDamagePercent;
        if (bonus <= 0f) return;

        Vector3? point = null;
        if (result.Victim.Body != null) point = result.Victim.Body.position;

        applyingBonus = true; // the bonus itself must not trigger another bonus
        try
        {
            AttackCaster.Caster(attribute, result.Victim, bonus, DamageType.True, point);
        }
        finally
        {
            applyingBonus = false;
        }
    }
    #endregion

    // On death and on disable. Revive starts clean.
    private void EndAllBuffs()
    {
        EndSpeedBuff();
        EndAttackSpeedBuff();
        EndLifesteal();
        EndEnhanced();
    }

    #region Tests
    [ContextMenu("Test/Basic Attack")] private void TestBasic() { if (Application.isPlaying) DeployBasicAttack(); }
    [ContextMenu("Test/Heavy Attack")] private void TestHeavy() { if (Application.isPlaying) DeployHeavyAttack(); }
    [ContextMenu("Test/Normal Skill")] private void TestNormal() { if (Application.isPlaying) DeployNormalSkill(); }
    [ContextMenu("Test/Burst Skill")] private void TestBurst() { if (Application.isPlaying) DeployBurstSkill(); }

    [ContextMenu("Test/Reset Cooldowns")]
    private void TestResetCooldowns() => ResetCooldowns();

    [ContextMenu("Test/Log Buffs")]
    private void TestLogBuffs()
        => Debug.Log($"{name}: lifesteal x{LifestealStacks} ({LifestealTimeLeft:0.0}s), speed {speedOn} ({SpeedBuffTimeLeft:0.0}s), "
            + $"empowered {empoweredReady}, attack speed {attackSpeedOn} ({AttackSpeedTimeLeft:0.0}s), "
            + $"enhanced {IsEnhanced} ({EnhancedTimeLeft:0.0}s)", this);
    #endregion
}