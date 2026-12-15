using UnityEngine;

public class Nolan : Pawn
{
    [Header("Normal Skill - Swipe shape")]
    [SerializeField] private float swipeRadius = 1.8f;
    [SerializeField] private float swipeOffset = 1f;

    [Header("Burst Skill - Thrust shape")]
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

    #region Kit (numbers come from the template)
    private void BasicAttack() => Perform(PawnAction.BasicAttack, target =>
    {
        if (!Strike(PawnAction.BasicAttack, target)) return;
        CameraManager.Shake(0.04f, 0.08f); // super light
        SpendStack();
    });

    private void HeavyAttack() => Perform(PawnAction.HeavyAttack, target =>
    {
        if (!Strike(PawnAction.HeavyAttack, target)) return;
        CameraManager.Impact(EffectWeight.Light);
        SpendStack();
    });

    private void NormalSkill()
    {
        bool started = Perform(PawnAction.NormalSkill, _ =>
        {
            if (HitCircle(PawnAction.NormalSkill, PointAhead(swipeOffset), swipeRadius))
                SkillLanded(EffectWeight.Medium);
        });

        if (started) GainStack();
    }

    private void BurstSkill()
    {
        Vector2 from = Position;

        // Without a target it still thrusts the full distance.
        bool started = Perform(PawnAction.BurstSkill, _ =>
        {
            // Everything along the path, plus the strike at the end, is hit once.
            Vector2 to = PointAhead(attackReach);
            Vector2 size = new Vector2(Vector2.Distance(from, to), thrustWidth);
            if (HitBox(PawnAction.BurstSkill, (from + to) * 0.5f, size, DirectionAngle))
                SkillLanded(EffectWeight.Heavy);
        }, thrustDistance);

        if (!started) return;
        GainStack();
        CameraManager.FakeLagForSeconds(0.25f); // camera trails behind the thrust
    }

    private void SkillLanded(EffectWeight weight)
    {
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

        AttackCaster.HealCaster(attribute, attribute, attribute.HP_Max * healPercent);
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