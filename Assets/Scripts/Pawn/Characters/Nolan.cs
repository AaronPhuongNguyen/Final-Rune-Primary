using UnityEngine;

public class Nolan : Pawn
{
    // All tuning lives in NolanTemplate. Without one, the class defaults apply.
    private NolanTemplate fallback;
    private NolanTemplate Data
    {
        get
        {
            NolanTemplate data = TemplateAs<NolanTemplate>();
            if (data != null) return data;
            if (fallback == null) fallback = ScriptableObject.CreateInstance<NolanTemplate>();
            return fallback;
        }
    }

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
        CameraManager.Shake(Kit.Feel.BasicShakeFirst, Kit.Feel.BasicShakeSecond);
        SpendStack();
    });

    private void HeavyAttack() => Perform(PawnAction.HeavyAttack, target =>
    {
        if (!Strike(PawnAction.HeavyAttack, target)) return;
        CameraManager.Impact(Kit.Feel.HeavyImpact);
        SpendStack();
    });

    private void NormalSkill()
    {
        bool started = Perform(PawnAction.NormalSkill, _ =>
        {
            NolanTemplate.SwipeData swipe = Data.Swipe;
            if (HitCircle(PawnAction.NormalSkill, PointAhead(swipe.Offset), swipe.Radius))
                SkillLanded(Kit.Feel.NormalSkillImpact);
        });

        if (started) GainStack();
    }

    private void BurstSkill()
    {
        Vector2 from = Position;
        NolanTemplate.ThrustData thrust = Data.Thrust;

        // Without a target it still thrusts the full distance.
        bool started = Perform(PawnAction.BurstSkill, _ =>
        {
            // Everything along the path, plus the strike at the end, is hit once.
            Vector2 to = PointAhead(attackReach);
            Vector2 size = new Vector2(Vector2.Distance(from, to), thrust.Width);
            if (HitBox(PawnAction.BurstSkill, (from + to) * 0.5f, size, DirectionAngle))
                SkillLanded(Kit.Feel.BurstSkillImpact);
        }, thrust.Distance);

        if (!started) return;
        GainStack();
        CameraManager.FakeLagForSeconds(Kit.Feel.BurstCameraLag); // camera trails behind the thrust
    }

    private void SkillLanded(EffectWeight weight)
    {
        CameraManager.Impact(weight);
        if (Data.CorePassive.SkillHitsSpendStacks) SpendStack();
    }
    #endregion

    #region Core Passive
    private void GainStack() => Stacks = Mathf.Min(Stacks + 1, Data.CorePassive.MaxStacks);

    private void SpendStack()
    {
        if (Stacks <= 0) return;
        Stacks--;

        AttackCaster.HealCaster(attribute, attribute, attribute.HP_Max * Data.CorePassive.HealPercent);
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