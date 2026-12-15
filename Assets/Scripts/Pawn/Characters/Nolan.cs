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

    [Header("Core Passive")]
    [SerializeField] private int maxStacks = 5;
    [SerializeField] private float healPercent = 0.03f;
    [Tooltip("Off: only Basic and Heavy hits spend stacks, so skill stacks can build up.")]
    [SerializeField] private bool skillHitsSpendStacks = true;

    public int Stacks { get; private set; }

    #region Unity
    protected override void OnEnable()
    {
        base.OnEnable();

        Stacks = 0;

        BasicAttackDeployed += BasicAttack;
        HeavyAttackDeployed += HeavyAttack;
        NormalSkillDeployed += NormalSkill;
        BurstSkillDeployed += BurstSkill;
    }

    protected override void OnDisable()
    {
        BasicAttackDeployed -= BasicAttack;
        HeavyAttackDeployed -= HeavyAttack;
        NormalSkillDeployed -= NormalSkill;
        BurstSkillDeployed -= BurstSkill;
        base.OnDisable();
    }
    #endregion

    #region Kit
    private void BasicAttack() => Perform(PawnAction.BasicAttack, basicCooldown, target =>
    {
        if (!Strike(target, attribute.ATK * basicScaling)) return;
        CameraManager.Shake(0.04f, 0.08f); // super light
        SpendStack();
    });

    private void HeavyAttack() => Perform(PawnAction.HeavyAttack, heavyCooldown, target =>
    {
        if (!Strike(target, attribute.ATK * heavyScaling)) return;
        CameraManager.Impact(EffectWeight.Light);
        SpendStack();
    });

    private void NormalSkill()
    {
        bool started = Perform(PawnAction.NormalSkill, normalCooldown, _ =>
        {
            var results = AttackCaster.CircleAoE(attribute, normalFlat + attribute.ATK * normalScaling,
                DamageType.Physical, PointAhead(swipeOffset), swipeRadius, EnemyLayer);
            SkillLanded(results, EffectWeight.Medium);
        });

        if (started) GainStack();
    }

    private void BurstSkill()
    {
        Vector2 from = Position;

        // Without a target it still thrusts the full distance.
        bool started = Perform(PawnAction.BurstSkill, burstCooldown, _ =>
        {
            // Everything along the path, plus the strike at the end, is hit once.
            Vector2 to = PointAhead(attackReach);
            Vector2 size = new Vector2(Vector2.Distance(from, to), thrustWidth);
            var results = AttackCaster.BoxAoE(attribute, burstFlat + attribute.ATK * burstScaling,
                DamageType.Physical, (from + to) * 0.5f, size, DirectionAngle, EnemyLayer);
            SkillLanded(results, EffectWeight.Heavy);
        }, thrustDistance);

        if (!started) return;
        GainStack();
        CameraManager.FakeLagForSeconds(0.25f); // camera trails behind the thrust
    }

    private void SkillLanded(System.Collections.Generic.List<DamageResult> results, EffectWeight weight)
    {
        if (!HasHit(results)) return;
        CameraManager.Impact(weight);
        if (skillHitsSpendStacks) SpendStack();
    }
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

    [ContextMenu("Test/Reset Cooldowns")]
    private void TestResetCooldowns() => ResetCooldowns();
    #endregion
}