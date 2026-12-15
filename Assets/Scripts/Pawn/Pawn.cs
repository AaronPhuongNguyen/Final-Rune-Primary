using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Serialization;

public enum ControllerType { None, Player, AI }
public enum TargetPriority { Nearest, Farthest }
public enum Facing { Right, Left }

[Flags]
public enum PawnAction
{
    BasicAttack = 1 << 0,
    HeavyAttack = 1 << 1,
    NormalSkill = 1 << 2,
    BurstSkill = 1 << 3,
    Dash = 1 << 4,
    Interact = 1 << 5
}

// Combat = holding a target and not casting. Moving = moving without a target.
public enum PawnState { Idle, Moving, Combat, Casting, Stunned, Dead }

public class Pawn : MonoBehaviour, ITick, Hurtbox
{
    [Header("Necessary")]
    [SerializeField] protected PawnTemplate template;
    [Tooltip("Used only when no template is assigned.")]
    [FormerlySerializedAs("Attribute")]
    [SerializeField] protected PawnAttribute attribute = new PawnAttribute();
    public ControllerType ControllerType;

    [Header("Auto Aim")]
    [SerializeField] private LayerMask enemyLayer;
    [SerializeField] private TargetPriority priority = TargetPriority.Nearest;
    [SerializeField, Min(0f)] private float scanRadius = 6f;
    [SerializeField, Min(0f)] private float scanCooldown = 0.5f;
    [Tooltip("Movement can't turn the pawn for this long after an aimed action.")]
    [SerializeField, Min(0f)] private float aimLockTime = 0.25f;
    [SerializeField] private PawnAction autoAimActions = (PawnAction)~0; // everything
    [SerializeField, Min(1)] private int bufferSize = 32;

    [Header("Approach")]
    [Tooltip("Part of the path to the target covered per action. 1 = right in front of it.")]
    [SerializeField, Range(0f, 1f)] protected float approachRatio = 1f;
    [SerializeField, Min(0f)] protected float stopDistance = 0.6f; // gap kept to the target
    [SerializeField, Min(0.02f)] protected float approachTime = 0.08f;
    [SerializeField, Min(0f)] protected float whiffStep = 0.3f;    // step when there is no target

    [Header("Movement & Hits")]
    [SerializeField] private bool movable = true;
    [SerializeField, Min(0f)] protected float attackReach = 1.2f;
    [Tooltip("Movement input is refused for this long after the state changes.")]
    [SerializeField, Min(0f)] private float stateChangeTime = 0.3f;

    [Header("Facing")]
    [Tooltip("On: the art faces right at scale +1. Off: the art faces left, so the flip is reversed.")]
    [SerializeField] private bool artFacesRight = true;

    [Header("Debug")]
    [SerializeField] protected bool debugMode; // no cooldowns
    [SerializeField] protected bool logCooldowns = true;
    [SerializeField] private PawnState state; // shown for watching, change it with SetState

    public virtual PawnTemplate Template => template;
    public virtual PawnAttribute GetAttribute() => attribute;

    // The template's kit, or the default values when none is assigned.
    private PawnTemplate fallbackKit;
    public PawnTemplate Kit => template != null ? template
        : fallbackKit != null ? fallbackKit
        : fallbackKit = CreateFallbackKit();

    // Child classes with their own template type return their own defaults here.
    protected virtual PawnTemplate CreateFallbackKit() => ScriptableObject.CreateInstance<PawnTemplate>();

    // For child classes with their own template type. Null if it is another type.
    protected T TemplateAs<T>() where T : PawnTemplate => Kit as T;

    #region Commands
    // Controllers (player, AI) call the methods, child classes listen to the events.
    public event Action CorePassiveTriggered;
    public event Action BasicAttackDeployed;
    public event Action HeavyAttackDeployed;
    public event Action NormalSkillDeployed;
    public event Action BurstSkillDeployed;
    public event Action DashDeployed;
    public event Action SprintDeployed;
    public event Action SprintEnded;
    public event Action InteractDeployed;
    public event Action<Vector2> MoveCommanded;

    // The pawn turns first, so listeners already read the new Direction.
    public void TriggerCorePassive() => CorePassiveTriggered?.Invoke();
    public void DeployBasicAttack() => Deploy(PawnAction.BasicAttack, BasicAttackDeployed);
    public void DeployHeavyAttack() => Deploy(PawnAction.HeavyAttack, HeavyAttackDeployed);
    public void DeployNormalSkill() => Deploy(PawnAction.NormalSkill, NormalSkillDeployed);
    public void DeployBurstSkill() => Deploy(PawnAction.BurstSkill, BurstSkillDeployed);

    // Dashes along the move input, or the facing direction when standing still. Never auto aims.
    public void DeployDash() => DeployDash(IsMoving || Time.time - lastInputTime <= 0.1f ? moveInput : Direction);

    public void DeployDash(Vector2 direction)
    {
        if (!CanDash) return;
        TurnTo(direction);
        if (Dash()) DashDeployed?.Invoke();
    }

    // Sprint stays on until StopSprint or empty stamina. False if it did not start.
    public bool DeploySprint()
    {
        if (!CanSprint) return false;
        IsSprinting = true;
        SprintDeployed?.Invoke();
        return true;
    }

    public void StopSprint()
    {
        if (!IsSprinting) return;
        IsSprinting = false;
        SprintEnded?.Invoke();
    }

    public void DeployInteraction() => Deploy(PawnAction.Interact, InteractDeployed);

    // Ignored while casting, stunned, dead or changing state.
    public void CommandMove(Vector2 direction)
    {
        if (direction == Vector2.zero) return;

        moveInput = direction; // remembered even while movement is refused, for Dash
        lastInputTime = Time.time;
        if (!CanMove) return;

        if (!IsAimLocked) TurnTo(direction);
        if (IsSprinting && !HasSprintStamina) StopSprint(); // spent by something else
        GFunctions.MoveThis(transform, direction, MoveSpeed);
        lastMoveTime = Time.time;
        DrainSprint(Time.deltaTime); // only real movement costs stamina
        RefreshState();
        MoveCommanded?.Invoke(direction);
    }

    private void Deploy(PawnAction action, Action deployed)
    {
        if (!CanAct) return;
        if ((autoAimActions & action) != 0) AimAtTarget();
        deployed?.Invoke();
    }
    #endregion

    #region State
    public PawnState State => state;
    public event Action<PawnState, PawnState> StateChanged; // previous, next
    public event Action Died;

    public bool IsCasting => state == PawnState.Casting;
    public bool IsStunned => state == PawnState.Stunned;
    public bool IsDead => state == PawnState.Dead;
    public bool IsInCombat => HasTarget;
    public bool IsMoving => Time.time - lastMoveTime <= 0.1f;
    public bool CanAct => isActiveAndEnabled && state != PawnState.Casting
        && state != PawnState.Stunned && state != PawnState.Dead;
    public bool IsChangingState => Time.time < stateChangeEndsAt;
    public bool CanMove => movable && CanAct && !IsChangingState; // actions are not delayed
    public float TimeInState => Time.time - stateStartTime;

    private float stateStartTime, lastMoveTime = float.NegativeInfinity, stunnedUntil, stateChangeEndsAt;

    // False if nothing changed. Only Revive can leave Dead.
    public bool SetState(PawnState next)
    {
        if (state == next || state == PawnState.Dead) return false;
        ChangeState(next);
        return true;
    }

    // Cancels the current action. A shorter stun never cuts a longer one.
    public void Stun(float seconds)
    {
        if (attribute.IsIronBody) return;
        StunExact(seconds * (1f - Mathf.Clamp01(attribute.CCResistance)));
    }

    // Resistance already applied, used by StunEffect.
    internal void StunExact(float seconds)
    {
        if (IsDead || seconds <= 0f) return;

        CancelAction();
        stunnedUntil = Mathf.Max(stunnedUntil, Time.time + seconds);
        SetState(PawnState.Stunned);
    }

    public void CancelAction()
    {
        ActionId++;
        pendingHit = null;
        pendingTarget = null;
        if (IsCasting) EndCast();
    }

    public void Revive()
    {
        if (!IsDead) return;
        attribute.CurrentHP = attribute.HP_Max;
        ChangeState(PawnState.Idle);
    }

    protected virtual void OnStateChanged(PawnState previous, PawnState next) { }

    private void ChangeState(PawnState next)
    {
        PawnState previous = state;
        state = next;
        stateStartTime = Time.time;

        // Starting and stopping to walk is exempt, or movement would lock itself.
        if (!IsLocomotion(previous) || !IsLocomotion(next))
            stateChangeEndsAt = Time.time + stateChangeTime;

        OnStateChanged(previous, next);
        StateChanged?.Invoke(previous, next);
    }

    private static bool IsLocomotion(PawnState value)
        => value == PawnState.Idle || value == PawnState.Moving;

    // The state to rest in when nothing forces another one.
    private PawnState FreeState()
        => HasTarget ? PawnState.Combat : IsMoving ? PawnState.Moving : PawnState.Idle;

    private void RefreshState()
    {
        if (CanAct) SetState(FreeState());
    }

    private void UpdateState()
    {
        if (IsDead)
        {
            if (attribute.IsAlive) ChangeState(PawnState.Idle); // revived from outside
            return;
        }

        if (!attribute.IsAlive) { Die(); return; }

        if (IsStunned)
        {
            if (Time.time >= stunnedUntil) SetState(FreeState());
            return;
        }

        RefreshState();
    }

    private void CheckDeath()
    {
        if (!attribute.IsAlive) Die();
    }

    private void Die()
    {
        if (IsDead) return;

        CancelAction();
        ClearEffects();
        ClearTargets();
        StopSprint();
        ChangeState(PawnState.Dead);
        Died?.Invoke();
    }
    #endregion

    #region Stamina & Dash
    public float Stamina { get; private set; }
    public float MaxStamina => Kit.Stamina.Max;
    public float StaminaPercent => MaxStamina > 0f ? Stamina / MaxStamina : 0f;
    public bool IsDashInvincible { get; private set; }

    public bool HasStamina(float cost) => debugMode || Stamina >= cost;

    // Dashes left in the current chain.
    public int DashesLeft => debugMode || Time.time >= chainResetAt
        ? Kit.Dash.MaxChain : Mathf.Max(0, Kit.Dash.MaxChain - dashChain);

    public bool CanDash => CanAct && movable && DashesLeft > 0 && HasStamina(Kit.Dash.StaminaCost);

    // Range scales with move speed: faster goes further, slower goes shorter.
    public float DashRange
        => Kit.Dash.Range * Mathf.Max(0f, MoveSpeed) / Mathf.Max(0.01f, Kit.Dash.ReferenceSpeed);

    public bool IsSprinting { get; private set; }
    public bool CanSprint => isActiveAndEnabled && !IsDead && movable && !IsSprinting && HasSprintStamina;
    public float SprintHoldTime => Kit.Sprint.HoldTime;
    public float MoveSpeed => attribute.Speed * (IsSprinting ? 1f + Kit.Sprint.SpeedBonus : 1f);
    private bool HasSprintStamina => debugMode || Stamina > 0f;

    private void DrainSprint(float dt)
    {
        if (!IsSprinting) return;
        SpendStamina(Kit.Sprint.StaminaPerSecond * dt);
        if (!HasSprintStamina) StopSprint();
    }

    private Vector2 moveInput;
    private float lastInputTime = float.NegativeInfinity;
    private int dashChain;
    private float chainResetAt, iFrameEndsAt;

    private void SpendStamina(float cost)
    {
        if (!debugMode) Stamina = Mathf.Max(0f, Stamina - cost);
    }

    private void TickStamina(float dt)
    {
        if (IsSprinting && IsMoving) return; // no regen while sprinting
        Stamina = Mathf.Min(MaxStamina, Stamina + MaxStamina / Mathf.Max(0.01f, Kit.Stamina.FullRestoreTime) * dt);
    }

    // Override to change how a hero dashes. False if it could not start.
    protected virtual bool Dash()
    {
        if (!CanDash) return false;
        DashData dash = Kit.Dash;

        if (Time.time >= chainResetAt) dashChain = 0;
        dashChain++;
        chainResetAt = Time.time + dash.ChainCooldown;

        SpendStamina(dash.StaminaCost);
        SetState(PawnState.Casting);
        StartIFrames(dash.IFrameTime);

        float duration = Mathf.Max(0.02f, dash.Duration);
        float range = DashRange;
        GFunctions.MoveThis(transform, Direction, range / duration, MoveType.Slide, range);
        FinishDash(duration);
        return true;
    }

    private async void FinishDash(float duration)
    {
        int id = ActionId;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            await Task.Yield();
            if (this == null || !Application.isPlaying || id != ActionId) return;
            elapsed += Time.deltaTime;
        }

        EndCast();
        stateChangeEndsAt = 0f; // walk again right after a dash
    }

    protected void StartIFrames(float seconds)
    {
        // Invincibility given by something else is left alone.
        if (seconds <= 0f || (attribute.IsInvincible && !IsDashInvincible)) return;

        attribute.IsInvincible = true;
        IsDashInvincible = true;
        iFrameEndsAt = Time.time + seconds;
    }

    private void EndIFrames()
    {
        if (!IsDashInvincible) return;
        attribute.IsInvincible = false;
        IsDashInvincible = false;
    }
    #endregion

    #region Cooldowns
    private readonly Dictionary<PawnAction, float> readyTimes = new Dictionary<PawnAction, float>();

    public float GetCooldownLeft(PawnAction action)
        => !debugMode && readyTimes.TryGetValue(action, out float ready)
            ? Mathf.Max(0f, ready - Time.time) : 0f;

    public bool IsReady(PawnAction action) => GetCooldownLeft(action) <= 0f;
    public void ResetCooldowns() => readyTimes.Clear();

    // Checks state, cooldown and energy, pays the cost, then enters Casting.
    protected bool TryCast(PawnAction action)
    {
        if (!CanAct) return false;

        float left = GetCooldownLeft(action);
        if (left > 0f)
        {
            if (logCooldowns) Debug.Log($"{name}: {action} on cooldown ({left:0.0}s)", this);
            return false;
        }

        if (!HasEnergy(action))
        {
            if (logCooldowns)
                Debug.Log($"{name}: {action} needs energy ({Energy:0}/{GetEnergyCost(action):0})", this);
            return false;
        }

        float staminaCost = GetStaminaCost(action);
        if (!HasStamina(staminaCost))
        {
            if (logCooldowns)
                Debug.Log($"{name}: {action} needs stamina ({Stamina:0}/{staminaCost:0})", this);
            return false;
        }

        SpendStamina(staminaCost);
        if (!debugMode) attribute.TrySpendEnergy(GetEnergyCost(action));
        readyTimes[action] = Time.time + GetCooldown(action);
        attribute.GainEnergy(GetSkill(action)?.EnergyOnCast ?? 0f);
        SetState(PawnState.Casting);
        return true;
    }

    protected void EndCast()
    {
        if (IsCasting) ChangeState(FreeState());
    }
    #endregion

    #region Skill Data
    public float Energy => attribute.CurrentEnergy;
    public float EnergyPercent => attribute.CurrentEnergy / PawnAttribute.MaxEnergy;

    public SkillData GetSkill(PawnAction action) => Kit.GetSkill(action);
    public float GetEnergyCost(PawnAction action) => GetSkill(action)?.EnergyCost ?? 0f;
    public bool HasEnergy(PawnAction action) => debugMode || Energy >= GetEnergyCost(action);
    public float GetStaminaCost(PawnAction action) => GetSkill(action)?.StaminaCost ?? 0f;
    public bool CanCast(PawnAction action)
        => CanAct && IsReady(action) && HasEnergy(action) && HasStamina(GetStaminaCost(action));
    public float GetDamage(PawnAction action) => GetSkill(action)?.GetDamage(attribute.ATK) ?? 0f;

    // Cooldown after cooldown reduction. Attack speed also shortens Basic and Heavy.
    public float GetCooldown(PawnAction action)
    {
        float cooldown = (GetSkill(action)?.Cooldown ?? 0f) * (1f - Mathf.Clamp(attribute.CooldownReduction, 0f, 0.9f));
        if ((action & (PawnAction.BasicAttack | PawnAction.HeavyAttack)) != 0) cooldown /= AttackSpeedMultiplier;
        return cooldown;
    }

    // 1 = normal. 1.3 = 30% faster. Also handy as the animator speed of attack clips.
    public float AttackSpeedMultiplier => Mathf.Max(0.1f, 1f + attribute.AttackSpeed);

    public void FillEnergy() => attribute.CurrentEnergy = PawnAttribute.MaxEnergy;
    #endregion

    #region Hero Actions
    // The base of every hero kit: cooldown -> approach -> hit -> free again.
    // whiffDistance: how far to slide without a target. approachSeconds: how long the approach takes.
    // maxTravel: the furthest the approach goes. False if it could not start.
    protected bool Perform(PawnAction action, Action<Collider2D> onHit, float? whiffDistance = null,
        float? approachSeconds = null, float maxTravel = Mathf.Infinity)
    {
        if (!TryCast(action)) return false;
        RunAction(action, onHit, true, whiffDistance ?? whiffStep, approachSeconds, maxTravel);
        return true;
    }

    // Same, for skills that stay where they are (buffs, self casts). onHit gets no target.
    protected bool PerformInPlace(PawnAction action, Action onHit)
    {
        if (!TryCast(action)) return false;
        RunAction(action, _ => onHit?.Invoke(), false, 0f, null, 0f);
        return true;
    }

    // The hit waits here until the animation calls AnimHit, or until its HitDelay passes.
    private Action<Collider2D> pendingHit;
    private Collider2D pendingTarget;
    private int castId;

    private async void RunAction(PawnAction action, Action<Collider2D> onHit, bool approach,
        float whiffDistance, float? approachSeconds, float maxTravel)
    {
        int id = ActionId;
        int cast = ++castId;
        pendingHit = null;

        Collider2D target = null;
        bool arrived = true;

        if (approach)
        {
            TryGetTarget(out target);
            arrived = await (target != null
                ? ApproachTarget(target, maxTravel, approachSeconds)
                : SlideForward(Mathf.Min(whiffDistance, maxTravel), approachSeconds));
        }
        else
        {
            await Task.Yield(); // the same timing as an approach
            if (this == null || !Application.isPlaying) return;
        }

        if (id != ActionId) return; // cancelled by stun, death or disable
        if (!arrived) { EndCast(); return; }

        pendingHit = onHit;
        pendingTarget = target;

        if (Kit.Anim.DrivenByAnimation)
        {
            // The animation calls AnimHit and AnimEnd. The timeout only frees a pawn whose clip never does.
            if (await WaitSeconds(Kit.Anim.Timeout, id, cast)) AnimEnd();
            return;
        }

        SkillData skill = GetSkill(action);
        float hitDelay = skill?.HitDelay ?? 0f;
        float duration = skill?.Duration ?? 0f;

        if (!await WaitSeconds(hitDelay, id, cast)) return;
        AnimHit();
        if (!await WaitSeconds(Mathf.Max(0f, duration - hitDelay), id, cast)) return;
        AnimEnd();
    }

    // Waits in game time (still during hit-stop). False if the action was cancelled or already ended.
    private async Task<bool> WaitSeconds(float seconds, int id, int cast)
    {
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            await Task.Yield();
            if (this == null || !Application.isPlaying || id != ActionId || cast != castId) return false;
            elapsed += Time.deltaTime;
        }
        return id == ActionId && cast == castId;
    }

    // ANIMATION EVENTS: add these names to a keyframe of an attack or skill clip.
    // They must stay public and the Animator must be on the same GameObject as the pawn.
    // AnimHit: the frame the action lands. Runs the hit once.
    public void AnimHit()
    {
        if (pendingHit == null) return;

        Action<Collider2D> hit = pendingHit;
        Collider2D target = pendingTarget;
        pendingHit = null;
        pendingTarget = null;

        try
        {
            hit(target);
        }
        catch (Exception e)
        {
            Debug.LogException(e, this); // an error in a kit must not leave the pawn stuck
        }
    }

    // AnimEnd: the last frame of the action. The pawn is free again.
    public void AnimEnd()
    {
        if (!IsCasting) return;

        AnimHit();  // a clip that skipped its hit frame still deals the hit
        castId++;   // stops the timers of this action
        EndCast();
    }

    // Single target hit within attackReach.
    protected bool Strike(Collider2D target, float damage, DamageType type = DamageType.Physical)
    {
        if (target == null || !target.gameObject.activeInHierarchy) return false;
        if (DistanceTo(target) > attackReach) return false;

        PawnAttribute victim = target.GetComponentInParent<Hurtbox>()?.GetAttribute();
        DamageResult result = AttackCaster.Caster(attribute, victim, damage, type, target.bounds.center);
        return result.Victim != null && result.FinalDamage > 0f;
    }

    // These use the skill's damage and give its energy. True if anything was hit.
    protected bool Strike(PawnAction action, Collider2D target)
    {
        SkillData skill = GetSkill(action);
        if (skill == null || !Strike(target, GetDamage(action), skill.DamageType)) return false;

        GainHitEnergy(skill, 1);
        return true;
    }

    protected bool HitCircle(PawnAction action, Vector2 center, float radius)
    {
        SkillData skill = GetSkill(action);
        return skill != null && Reward(skill, AttackCaster.CircleAoE(
            attribute, GetDamage(action), skill.DamageType, center, radius, enemyLayer));
    }

    protected bool HitBox(PawnAction action, Vector2 center, Vector2 size, float angle)
    {
        SkillData skill = GetSkill(action);
        return skill != null && Reward(skill, AttackCaster.BoxAoE(
            attribute, GetDamage(action), skill.DamageType, center, size, angle, enemyLayer));
    }

    private bool Reward(SkillData skill, List<DamageResult> results)
    {
        int hits = 0;
        foreach (var result in results)
            if (result.Victim != null && result.FinalDamage > 0f) hits++;

        GainHitEnergy(skill, hits);
        return hits > 0;
    }

    private void GainHitEnergy(SkillData skill, int hits) => attribute.GainEnergy(skill.EnergyPerHit * hits);

    protected static bool HasHit(List<DamageResult> results)
        => results.Exists(r => r.Victim != null && r.FinalDamage > 0f);
    #endregion

    #region Effects
    private readonly List<PawnEffect> effects = new List<PawnEffect>();
    private readonly List<PawnEffect> tickBuffer = new List<PawnEffect>();

    public IReadOnlyList<PawnEffect> Effects => effects;
    public event Action<PawnEffect> EffectAdded, EffectRemoved;

    // One instance per effect class: applying it again stacks or refreshes it.
    public PawnEffect AddEffect(PawnEffect effect)
    {
        if (effect == null || IsDead) return null;

        if (effect.IsCrowdControl && attribute.IsIronBody) return null;

        // Buffs ignore CC resistance. Debuffs are shortened by it.
        float scale = 1f;
        if (effect.IsDebuff)
        {
            scale = 1f - Mathf.Clamp01(attribute.CCResistance);
            if (scale <= 0f) return null; // fully immune
        }

        PawnEffect existing = FindEffect(effect.GetType());
        if (existing != null)
        {
            existing.DurationScale = scale;
            existing.Reapply();
            return existing;
        }

        effects.Add(effect);
        effect.DurationScale = scale;
        effect.Apply(this);
        EffectAdded?.Invoke(effect);
        return effect;
    }

    public T GetEffect<T>() where T : PawnEffect => FindEffect(typeof(T)) as T;
    public bool HasEffect<T>() where T : PawnEffect => GetEffect<T>() != null;
    public bool RemoveEffect<T>() where T : PawnEffect => RemoveEffect(GetEffect<T>());

    public bool RemoveEffect(PawnEffect effect)
    {
        if (effect == null || !effects.Remove(effect)) return false;

        effect.Expire();
        EffectRemoved?.Invoke(effect);
        return true;
    }

    public void ClearEffects()
    {
        for (int i = effects.Count - 1; i >= 0; i--)
            if (i < effects.Count) RemoveEffect(effects[i]);
    }

    private PawnEffect FindEffect(Type type)
    {
        foreach (var effect in effects)
            if (effect.GetType() == type) return effect;
        return null;
    }

    private void TickEffects(float dt)
    {
        // A copy, because an effect may add or remove effects while ticking.
        tickBuffer.Clear();
        tickBuffer.AddRange(effects);

        foreach (var effect in tickBuffer)
        {
            if (!effects.Contains(effect)) continue;

            effect.Tick(dt);
            if (effect.IsExpired) RemoveEffect(effect);
        }
    }
    #endregion

    #region Direction
    // Direction is the aim (any angle), used by dashes, slides and hit shapes.
    // Facing is only Right or Left, for the sprite. A pawn holding a target always faces it.
    public Vector2 Direction { get; private set; } = Vector2.right;
    public Facing Facing { get; private set; } = Facing.Right;
    public event Action<Vector2> DirectionChanged;
    public event Action<Facing> FacingChanged;

    public float DirectionAngle => Mathf.Atan2(Direction.y, Direction.x) * Mathf.Rad2Deg;
    public bool IsFacingRight => Facing == Facing.Right;
    public bool IsAimLocked => Time.time < aimLockedUntil;
    private float aimLockedUntil;

    // Turns the aim and the side. Actions use this, because they look at what they hit.
    public void FaceDirection(Vector2 direction)
    {
        if (direction == Vector2.zero) return;
        direction = direction.normalized;

        SetAim(direction);
        FaceSide(direction.x);
    }

    public void FacePoint(Vector2 point) => FaceDirection(point - Position);

    public void SetFacing(Facing facing)
    {
        if (Facing == facing) return;
        Facing = facing;
        ApplyFacingScale();
        FacingChanged?.Invoke(facing);
    }

    // Scale X is multiplied by -1 or 1, so the whole pawn mirrors, children and rotations included.
    private void ApplyFacingScale()
    {
        Vector3 s = transform.localScale;
        float x = Mathf.Abs(s.x);
        s.x = (Facing == Facing.Left) == artFacesRight ? -x : x;
        transform.localScale = s;
    }

    // Picks the side from a horizontal offset. Straight up or down keeps the current side.
    public void FaceSide(float x)
    {
        if (Mathf.Abs(x) < 0.01f) return;
        SetFacing(x > 0f ? Facing.Right : Facing.Left);
    }

    // Looks at the current target. False if there is none.
    public bool FaceTarget()
    {
        if (!HasTarget) return false;
        FaceSide(CurrentTarget.bounds.center.x - Position.x);
        return true;
    }

    // Movement and dash turn the aim, but a pawn holding a target keeps looking at it.
    private void TurnTo(Vector2 direction)
    {
        if (direction == Vector2.zero) return;
        direction = direction.normalized;

        SetAim(direction);
        if (!HasTarget) FaceSide(direction.x);
    }

    private void SetAim(Vector2 direction)
    {
        if (direction == Direction) return;
        Direction = direction;
        DirectionChanged?.Invoke(Direction);
    }

    // A point in front of the pawn, handy as the 'to' of AttackCaster.
    public Vector2 PointAhead(float distance) => Position + Direction * distance;
    #endregion

    #region Approach
    // Raised when the pawn is disabled, which cancels running actions.
    protected int ActionId { get; private set; }

    public float DistanceTo(Collider2D target)
        => Vector2.Distance(Position, target.ClosestPoint(Position));

    // Child classes call this after their own checks, so a skill on cooldown never slides.
    // maxTravel limits the distance, e.g. for a short range attack.
    // seconds: how long the slide takes, approachTime when empty (use a longer one for a leap).
    protected Task<bool> ApproachTarget(Collider2D target, float maxTravel = Mathf.Infinity, float? seconds = null)
    {
        if (target == null) return SlideForward(Mathf.Min(whiffStep, maxTravel), seconds);

        FacePoint(target.bounds.center);
        float gap = Mathf.Max(0f, DistanceTo(target) - stopDistance);
        return SlideForward(Mathf.Min(gap * approachRatio, maxTravel), seconds);
    }

    // Slides along Direction and waits for it. False if cancelled or the pawn died.
    protected async Task<bool> SlideForward(float distance, float? seconds = null)
    {
        int id = ActionId;
        float time = Mathf.Max(0.02f, seconds ?? approachTime);
        GFunctions.MoveThis(transform, Direction, distance / time, MoveType.Slide, distance);

        float elapsed = 0f;
        do
        {
            await Task.Yield();
            if (this == null || !Application.isPlaying || id != ActionId) return false;
            elapsed += Time.deltaTime; // stays still during hit-stop
        }
        while (elapsed < time);

        return attribute.IsAlive;
    }
    #endregion

    #region Targeting
    private Collider2D[] hitBuffer;
    private Collider2D[] targetColliders;
    private PawnAttribute[] targetAttributes;
    private int targetCount;
    private float nextScanTime;

    public Vector2 Position => transform.position;
    public Collider2D CurrentTarget { get; private set; }
    public bool HasTarget => CurrentTarget != null;
    public TargetPriority Priority => priority;
    public LayerMask EnemyLayer => enemyLayer;
    public float ScanRadius => scanRadius;

    public void SetEnemyLayer(LayerMask layer)
    {
        if (enemyLayer.value == layer.value) return;
        enemyLayer = layer;
        ClearTargets();
    }

    public void SetPriority(TargetPriority value)
    {
        priority = value;
        DropTarget(); // the next aim picks by the new priority
    }

    public void SetScanRadius(float radius)
    {
        scanRadius = Mathf.Max(0f, radius);
        ClearTargets();
    }

    private PawnAttribute currentAttribute;

    // Turns toward the cached target. Caches a new one if there is none.
    public bool AimAtTarget()
    {
        if (!TryGetTarget(out Collider2D target)) return false;

        FacePoint(target.bounds.center);
        aimLockedUntil = Time.time + aimLockTime;
        return true;
    }

    // Keeps the cached target until it dies, is disabled or leaves the scan radius.
    public bool TryGetTarget(out Collider2D target)
    {
        ValidateTarget();
        if (!HasTarget && FindTarget(out Collider2D found, out PawnAttribute other))
            Cache(found, other);

        target = CurrentTarget;
        return target != null;
    }

    // Lock on to a specific enemy. False if it can't be targeted.
    public bool SetTarget(Collider2D target)
    {
        if (target == null) return false;

        PawnAttribute other = target.GetComponentInParent<Hurtbox>()?.GetAttribute();
        if (other == null || other == attribute || !IsValidTarget(target, other)) return false;

        Cache(target, other);
        return true;
    }

    public void DropTarget()
    {
        CurrentTarget = null;
        currentAttribute = null;
        RefreshState();
    }

    // Drops the current target and picks again by priority.
    public bool Retarget()
    {
        DropTarget();
        nextScanTime = 0f;
        return TryGetTarget(out _);
    }

    private void Cache(Collider2D target, PawnAttribute other)
    {
        CurrentTarget = target;
        currentAttribute = other;
        RefreshState();
    }

    private void ValidateTarget()
    {
        if (currentAttribute == null) return;
        if (!IsValidTarget(CurrentTarget, currentAttribute)) DropTarget();
    }

    // Best enemy from the last scan. Scans again only when off cooldown.
    private bool FindTarget(out Collider2D target, out PawnAttribute attributeFound)
    {
        if (Time.time >= nextScanTime) Scan();

        target = null;
        attributeFound = null;
        float best = 0f;

        for (int i = 0; i < targetCount; i++)
        {
            if (!IsValidTarget(targetColliders[i], targetAttributes[i])) continue;

            float distance = SqrDistanceTo(targetColliders[i]);
            bool better = priority == TargetPriority.Nearest ? distance < best : distance > best;
            if (target != null && !better) continue;

            target = targetColliders[i];
            attributeFound = targetAttributes[i];
            best = distance;
        }

        return target != null;
    }

    // Ignores the cooldown, e.g. right after a teleport.
    public void ForceScan()
    {
        ClearTargets();
        Scan();
    }

    public void ClearTargets()
    {
        targetCount = 0;
        nextScanTime = 0f;
        DropTarget();
    }

    public float DistanceToTarget()
        => HasTarget ? Mathf.Sqrt(SqrDistanceTo(CurrentTarget)) : Mathf.Infinity;

    public bool IsTargetInRange(float range) => DistanceToTarget() <= range;

    private void Scan()
    {
        nextScanTime = Time.time + scanCooldown;
        EnsureBuffers();

        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(enemyLayer);
        int hits = Physics2D.OverlapCircle(Position, scanRadius, filter, hitBuffer);

        targetCount = 0;
        for (int i = 0; i < hits; i++)
        {
            var hurtbox = hitBuffer[i].GetComponentInParent<Hurtbox>();
            PawnAttribute other = hurtbox?.GetAttribute();
            if (other == null || other == GetAttribute() || !other.IsAlive) continue;

            targetColliders[targetCount] = hitBuffer[i];
            targetAttributes[targetCount] = other;
            targetCount++;
        }
    }

    private void EnsureBuffers()
    {
        if (hitBuffer != null && hitBuffer.Length == bufferSize) return;
        hitBuffer = new Collider2D[bufferSize];
        targetColliders = new Collider2D[bufferSize];
        targetAttributes = new PawnAttribute[bufferSize];
    }

    // A cached target may have died, been pooled or walked away since the scan.
    private bool IsValidTarget(Collider2D target, PawnAttribute other)
        => target != null
        && target.enabled
        && target.gameObject.activeInHierarchy
        && other.IsAlive
        && SqrDistanceTo(target) <= scanRadius * scanRadius;

    // Measured to the closest edge, the same way the scan circle detects it.
    private float SqrDistanceTo(Collider2D target)
        => (target.ClosestPoint(Position) - Position).sqrMagnitude;
    #endregion

    #region Unity
    protected virtual void Awake()
    {
        // Each pawn gets its own copy, so the template asset is never modified.
        if (template != null) attribute = template.Attributes.Clone();
    }

    protected virtual void OnEnable()
    {
        attribute.Spawn();
        attribute.Body = transform;
        attribute.OnDamageTaken += CheckDeath;
        state = PawnState.Idle;
        stateStartTime = Time.time;
        lastMoveTime = float.NegativeInfinity;
        aimLockedUntil = stunnedUntil = stateChangeEndsAt = 0f;
        ResetCooldowns();
        pendingHit = null;
        castId++;
        Stamina = MaxStamina;
        IsSprinting = false;
        dashChain = 0;
        chainResetAt = 0f;
        lastInputTime = float.NegativeInfinity;
        ClearTargets();
        TickManager.AddTick(this);
    }

    protected virtual void OnDisable()
    {
        TickManager.RemoveTick(this);
        CancelAction();
        EndIFrames();
        StopSprint();
        ClearEffects(); // before Despawn, so effects can undo their bonuses
        ClearTargets();
        attribute.Despawn();
    }
    #endregion

    #region Tick
    // Child classes that override this must call base.Tick(dt).
    public virtual void Tick(float dt)
    {
        if (IsDashInvincible && Time.time >= iFrameEndsAt) EndIFrames();
        if (!IsDead)
        {
            TickStamina(dt);
            TickEffects(dt);
        }
        ValidateTarget();
        UpdateState();
        if (!IsDead) FaceTarget(); // in combat, look at the target
    }
    #endregion

    #region Debug
    // Yellow: scan range. Green: facing. Red: current target.
    protected virtual void OnDrawGizmosSelected()
    {
        Vector3 origin = transform.position;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(origin, scanRadius);

        Gizmos.color = Color.green;
        Gizmos.DrawLine(origin, origin + (Vector3)(Direction * 1.5f));

        if (CurrentTarget == null) return;
        Gizmos.color = Color.red;
        Gizmos.DrawLine(origin, CurrentTarget.bounds.center);
    }

    [ContextMenu("Test/Aim At Target")]
    private void TestAim()
    {
        if (!Application.isPlaying) return;
        ForceScan();
        Debug.Log(AimAtTarget() ? $"Aimed at {CurrentTarget.name}" : "No target in range", this);
    }

    [ContextMenu("Test/Toggle Debug Mode")]
    private void TestDebugMode()
    {
        debugMode = !debugMode;
        Debug.Log($"{name}: Debug Mode {(debugMode ? "ON, no cooldowns" : "OFF")}", this);
    }

    [ContextMenu("Test/Dash")] private void TestDash() { if (Application.isPlaying) DeployDash(); }
    [ContextMenu("Test/Toggle Sprint")]
    private void TestSprint()
    {
        if (!Application.isPlaying) return;
        if (IsSprinting) StopSprint(); else DeploySprint();
    }
    [ContextMenu("Test/Stun 2 Seconds")] private void TestStun() { if (Application.isPlaying) Stun(2f); }
    [ContextMenu("Test/Fill Energy")] private void TestEnergy() { if (Application.isPlaying) FillEnergy(); }
    [ContextMenu("Test/Clear Effects")] private void TestClear() { if (Application.isPlaying) ClearEffects(); }
    #endregion
}