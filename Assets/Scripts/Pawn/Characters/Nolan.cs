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
        HeavyAttackDeployed += HeavyAttack;
        DashDeployed += AnimDash;
        Died += EndAllBuffs;
        Died += DeathAnim;
        attribute.OnDealDamage += EnhancedProc;
        attribute.OnDamageTaken += AE_GetHurt;

        AnimReset();
    }

    protected override void OnDisable()
    {
        BasicAttackDeployed -= BasicAttack;
        NormalSkillDeployed -= NormalSkill;
        BurstSkillDeployed -= BurstSkill;
        HeavyAttackDeployed -= HeavyAttack;
        DashDeployed -= AnimDash;
        Died -= EndAllBuffs;
        Died -= DeathAnim;
        attribute.OnDealDamage -= EnhancedProc;
        attribute.OnDamageTaken -= AE_GetHurt;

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

        AnimTick(dt);
    }
    #endregion

    #region Kit
    // Every hit below runs on the hit frame: AnimHit from the animation, or the SkillData timing.
    // Every action first asks CanCast (cooldown, energy, stamina, stun...), then plays its animation,
    // then runs its logic. A refused cast does nothing at all.

    // Basic Attack: unchanged, but it carries the Normal Skill's extra damage when empowered.
    private void BasicAttack()
    {
        if (!CanCast(PawnAction.BasicAttack)) return;

        bool empowered = empoweredReady; // decided the moment it is deployed
        BasicAnim(empowered);

        Perform(PawnAction.BasicAttack, target =>
        {
            if (!Strike(PawnAction.BasicAttack, target)) return;
            CameraManager.Shake(Kit.Feel.BasicShakeFirst, Kit.Feel.BasicShakeSecond);
            if (empowered)
            {
                EmpoweredStrike(target);
                CameraManager.Impact(Kit.Feel.NormalSkillImpact); // the Special swing lands heavy
            }
        });

        if (empowered) ConvertSpeedToAttackSpeed();
    }

    // Heavy Attack: Pawn only announces it, the hit is Nolan's.
    private void HeavyAttack()
    {
        if (!CanCast(PawnAction.HeavyAttack)) return;
        HeavyAnim();

        Perform(PawnAction.HeavyAttack, target =>
        {
            if (Strike(PawnAction.HeavyAttack, target)) CameraManager.Impact(Kit.Feel.HeavyImpact);
        });
    }

    // Normal Skill: Total Speed up, and the next Basic Attack is empowered.
    private void NormalSkill()
    {
        if (!CanCast(PawnAction.NormalSkill)) return;
        AnimTrigger(pNSkill);

        PerformInPlace(PawnAction.NormalSkill, () =>
        {
            StartSpeedBuff();
            GrantLifesteal();
        });
    }

    // Burst Skill: leap to the target and strike it. Then the enhanced form begins.
    private void BurstSkill()
    {
        if (!CanCast(PawnAction.BurstSkill)) return;

        NolanTemplate.LeapData leap = Data.Leap;
        AnimTrigger(pBurst);

        Perform(PawnAction.BurstSkill, target =>
        {
            // The strike comes first, so it does not trigger the enhanced form's own bonus.
            if (Strike(PawnAction.BurstSkill, target)) CameraManager.Impact(Kit.Feel.BurstSkillImpact);
            StartEnhanced();
            GrantLifesteal();
        }, whiffDistance: leap.Distance, approachSeconds: leap.Time, maxTravel: leap.Distance);

        CameraManager.FakeLagForSeconds(Kit.Feel.BurstCameraLag); // camera trails behind the leap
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

    #region Animation
    // Drives NolanPrefab.controller. Hits and action ends come from the clips' AnimHit / AnimEnd events,
    // so turn on Anim.DrivenByAnimation in the template.
    // Special = the empowered Basic Attack after Normal Skill. SkillRun plays while the speed buff is on.
    private Animator anim;
    private Animator Anim => anim != null ? anim : (anim = GetComponentInChildren<Animator>());

    private static readonly int pAttack = Animator.StringToHash("Attack"), pHeavy = Animator.StringToHash("Heavy"),
        pNSkill = Animator.StringToHash("NSkill"), pBurst = Animator.StringToHash("Burst"),
        pDash = Animator.StringToHash("Dash"), pHurt = Animator.StringToHash("Hurt"),
        pAttackIndex = Animator.StringToHash("AttackIndex"), pHeavyIndex = Animator.StringToHash("HeavyIndex"),
        pMoving = Animator.StringToHash("IsMoving"), pSkill = Animator.StringToHash("SkillActive"),
        pEmpowered = Animator.StringToHash("Empowered"), pDead = Animator.StringToHash("Dead");

    private const float TriggerLife = 0.35f;     // a trigger from a failed cast must not fire later
    private int lastAttack = -1, lastHeavy = 1;
    private float clearTriggersAt;

    private void AnimReset()
    {
        if (Anim == null) return;
        Anim.SetBool(pDead, false);
        Anim.SetBool(pMoving, false);
        Anim.SetBool(pSkill, false);
        Anim.SetBool(pEmpowered, false);
    }

    private void AnimTick(float dt)
    {
        if (Anim == null || dt <= 0f) return;

        Anim.SetBool(pMoving, IsMoving); // Pawn's own movement check
        Anim.SetBool(pSkill, speedOn);

        if (clearTriggersAt > 0f && Time.time >= clearTriggersAt)
        {
            clearTriggersAt = 0f;
            Anim.ResetTrigger(pAttack);
            Anim.ResetTrigger(pHeavy);
            Anim.ResetTrigger(pNSkill);
            Anim.ResetTrigger(pBurst);
            Anim.ResetTrigger(pHurt);
        }
    }

    private void AnimTrigger(int hash)
    {
        if (Anim == null) return;
        Anim.SetTrigger(hash);
        clearTriggersAt = Time.time + TriggerLife;
    }

    // Random between the 3 basics, never the same twice in a row. Empowered plays Special.
    private void BasicAnim(bool empowered)
    {
        if (Anim == null) return;
        int i; do i = RNG.GetInt(0, 3); while (i == lastAttack);
        lastAttack = i;
        Anim.SetInteger(pAttackIndex, i);
        Anim.SetBool(pEmpowered, empowered); // only read at the attack, so it is set here and not in Tick
        AnimTrigger(pAttack);
    }

    private void HeavyAnim()
    {
        if (Anim == null) return;
        lastHeavy = 1 - lastHeavy; // left->right, then right->left
        Anim.SetInteger(pHeavyIndex, lastHeavy);
        AnimTrigger(pHeavy);
    }

    private void DeathAnim() { if (Anim != null) Anim.SetBool(pDead, true); }

    private void AnimDash() => AnimTrigger(pDash); // DashDeployed only fires when the dash really started

    // A stun cancels the action, so the hurt clip takes over.
    protected override void OnStateChanged(PawnState previous, PawnState next)
    {
        base.OnStateChanged(previous, next);
    }

    // Animation Events from the clips (AnimHit and AnimEnd are Pawn's).
    private void AE_GetHurt() => AnimTrigger(pHurt);
    private void AE_CameraShake(string s) => CameraManager.Shake(0.06f, 0.12f); // slight, on cast of heavy / special
    private void AE_Trail(string state) { }  // "on" / "off": toggle the weapon trail here
    private void AE_Step() { }               // run dust / footstep sound here
    #endregion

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