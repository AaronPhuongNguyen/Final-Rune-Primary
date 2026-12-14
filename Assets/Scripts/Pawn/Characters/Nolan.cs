using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public class Nolan : Pawn
{
    [Header("Basic Attack")]
    [SerializeField] private float basicCooldown = 1f;
    [SerializeField] private float basicScaling = 1f;      // 100% ATK

    [Header("Heavy Attack")]
    [SerializeField] private float heavyCooldown = 3f;
    [SerializeField] private float heavyScaling = 1.25f;   // 125% ATK

    [Header("Normal Skill - Swipe")]
    [SerializeField] private float normalCooldown = 12f;
    [SerializeField] private float normalFlat = 15f;
    [SerializeField] private float normalScaling = 2.4f;
    [SerializeField] private float swipeRadius = 1.8f;
    [SerializeField] private float swipeOffset = 1f;

    [Header("Burst Skill - Thrust")]
    [SerializeField] private float burstCooldown = 20f;
    [SerializeField] private float burstFlat = 25f;
    [SerializeField] private float burstScaling = 3f;
    [SerializeField] private float thrustDistance = 4f;
    [SerializeField] private float thrustWidth = 1.5f;

    [Header("Reach")]
    [SerializeField] private float attackReach = 1.2f;

    [Header("Core Passive")]
    [SerializeField] private int maxStacks = 5;
    [SerializeField] private float healPercent = 0.03f;
    [Tooltip("Off: only Basic and Heavy hits spend stacks, so skill stacks can build up.")]
    [SerializeField] private bool skillHitsSpendStacks = true;

    [Header("Debug")]
    [SerializeField] private bool debugMode; // no skill cooldowns
    [SerializeField] private bool logCooldowns = true;

    public int Stacks { get; private set; }

    private float basicReadyAt, heavyReadyAt, normalReadyAt, burstReadyAt;
    private bool isActing;

    #region Unity
    protected override void OnEnable()
    {
        base.OnEnable();

        Stacks = 0;
        basicReadyAt = heavyReadyAt = normalReadyAt = burstReadyAt = 0f;

        BasicAttackDeployed += BasicAttack;
        HeavyAttackDeployed += HeavyAttack;
        NormalSkillDeployed += NormalSkill;
        BurstSkillDeployed += BurstSkill;
        MoveCommanded += Move;
    }

    protected override void OnDisable()
    {
        BasicAttackDeployed -= BasicAttack;
        HeavyAttackDeployed -= HeavyAttack;
        NormalSkillDeployed -= NormalSkill;
        BurstSkillDeployed -= BurstSkill;
        MoveCommanded -= Move;

        isActing = false;
        base.OnDisable();
    }
    #endregion

    #region Movement
    private void Move(Vector2 direction)
    {
        if (!isActing) GFunctions.MoveThis(transform, direction, attribute.Speed);
    }
    #endregion

    #region Kit
    private async void BasicAttack()
    {
        if (!TryStart("Basic Attack", ref basicReadyAt, basicCooldown)) return;

        TryGetTarget(out Collider2D target);
        if (!await Reach(ApproachTarget(target))) return;

        if (Strike(target, attribute.ATK * basicScaling))
        {
            CameraManager.Shake(0.04f, 0.08f); // super light
            SpendStack();
        }
        isActing = false;
    }

    private async void HeavyAttack()
    {
        if (!TryStart("Heavy Attack", ref heavyReadyAt, heavyCooldown)) return;

        TryGetTarget(out Collider2D target);
        if (!await Reach(ApproachTarget(target))) return;

        if (Strike(target, attribute.ATK * heavyScaling))
        {
            CameraManager.Impact(EffectWeight.Light);
            SpendStack();
        }
        isActing = false;
    }

    private async void NormalSkill()
    {
        if (!TryStart("Normal Skill", ref normalReadyAt, normalCooldown)) return;
        GainStack();

        TryGetTarget(out Collider2D target);
        if (!await Reach(ApproachTarget(target))) return;

        var results = AttackCaster.CircleAoE(attribute, normalFlat + attribute.ATK * normalScaling,
            DamageType.Physical, PointAhead(swipeOffset), swipeRadius, EnemyLayer);

        if (HasHit(results))
        {
            CameraManager.Impact(EffectWeight.Medium);
            if (skillHitsSpendStacks) SpendStack();
        }
        isActing = false;
    }

    private async void BurstSkill()
    {
        if (!TryStart("Burst Skill", ref burstReadyAt, burstCooldown)) return;
        GainStack();

        TryGetTarget(out Collider2D target);
        Vector2 from = Position;
        CameraManager.FakeLagForSeconds(0.25f); // camera trails behind the thrust

        // Without a target it still thrusts the full distance.
        var thrust = target != null ? ApproachTarget(target) : SlideForward(thrustDistance);
        if (!await Reach(thrust)) return;

        // Everything along the path, plus the strike at the end, is hit once.
        Vector2 to = PointAhead(attackReach);
        Vector2 size = new Vector2(Vector2.Distance(from, to), thrustWidth);
        var results = AttackCaster.BoxAoE(attribute, burstFlat + attribute.ATK * burstScaling,
            DamageType.Physical, (from + to) * 0.5f, size, DirectionAngle, EnemyLayer);

        if (HasHit(results))
        {
            CameraManager.Impact(EffectWeight.Heavy);
            if (skillHitsSpendStacks) SpendStack();
        }
        isActing = false;
    }
    #endregion

    #region Action Helpers
    private bool TryStart(string skill, ref float readyAt, float cooldown)
    {
        if (!attribute.IsAlive || isActing) return false;

        if (!debugMode && Time.time < readyAt)
        {
            if (logCooldowns) Debug.Log($"{name}: {skill} on cooldown ({readyAt - Time.time:0.0}s)", this);
            return false;
        }

        readyAt = Time.time + cooldown;
        isActing = true;
        return true;
    }

    // Waits for the slide. Frees the pawn if it died on the way.
    private async Task<bool> Reach(Task<bool> slide)
    {
        int id = ActionId;
        bool arrived = await slide;

        if (id != ActionId) return false; // disabled, already reset
        if (!arrived) isActing = false;
        return arrived;
    }

    // Single target hit. AttackCaster shows the damage popup.
    private bool Strike(Collider2D target, float damage)
    {
        if (target == null || !target.gameObject.activeInHierarchy) return false;
        if (DistanceTo(target) > attackReach) return false;

        PawnAttribute victim = target.GetComponentInParent<Hurtbox>()?.GetAttribute();
        DamageResult result = AttackCaster.Caster(attribute, victim, damage,
            DamageType.Physical, target.bounds.center);

        return result.Victim != null && result.FinalDamage > 0f;
    }

    private static bool HasHit(List<DamageResult> results)
        => results.Exists(r => r.Victim != null && r.FinalDamage > 0f);
    #endregion

    #region Core Passive
    private void GainStack() => Stacks = Mathf.Min(Stacks + 1, maxStacks);

    private void SpendStack()
    {
        if (Stacks <= 0) return;
        Stacks--;

        float before = attribute.CurrentHP;
        attribute.IncreaseHP(attribute.HP_Max * healPercent);

        float healed = attribute.CurrentHP - before; // 0 at full HP
        if (healed > 0f) DamagePopUpManager.ShowHeal(healed, transform.position);
        TriggerCorePassive();
    }
    #endregion

    #region Tests
    [ContextMenu("Test/Basic Attack")] private void TestBasic() { if (Application.isPlaying) DeployBasicAttack(); }
    [ContextMenu("Test/Heavy Attack")] private void TestHeavy() { if (Application.isPlaying) DeployHeavyAttack(); }
    [ContextMenu("Test/Normal Skill")] private void TestNormal() { if (Application.isPlaying) DeployNormalSkill(); }
    [ContextMenu("Test/Burst Skill")] private void TestBurst() { if (Application.isPlaying) DeployBurstSkill(); }

    [ContextMenu("Test/Toggle Debug Mode")]
    private void TestDebugMode()
    {
        debugMode = !debugMode;
        Debug.Log($"{name}: Debug Mode {(debugMode ? "ON, no cooldowns" : "OFF")}", this);
    }

    [ContextMenu("Test/Reset Cooldowns")]
    private void TestResetCooldowns() => basicReadyAt = heavyReadyAt = normalReadyAt = burstReadyAt = 0f;
    #endregion
}