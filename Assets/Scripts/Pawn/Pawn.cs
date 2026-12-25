using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public enum ControllerType { None, Player, AI }
// Combat = holding a target and not casting. Moving = moving without a target.
public enum PawnState { Idle, Moving, Combat, Casting, Dead }


[DefaultExecutionOrder(15)]
public class Pawn : MonoBehaviour, ITick, ILateTick, Hurtbox
{
    #region Inspector
    [Header("Necessary")]
    [FormerlySerializedAs("Attribute")]
    [SerializeField] protected PawnAttribute attribute = new PawnAttribute();
    public ControllerType ControllerType;

    [Header("Targeting")]
    [SerializeField] private LayerMask enemyLayer;
    [SerializeField, Min(0f)] private float scanRadius = 6f;
    [SerializeField, Min(1)] private int bufferSize = 32;

    [Header("Movement")]
    [SerializeField] private bool movable = true;

    [Header("Rotation")]
    [Tooltip("Turned toward where the pawn looks. Empty = the whole pawn.")]
    [SerializeField] private Transform pivot;
    [Tooltip("Where the art points unrotated: 0 = right, 90 = up.")]
    [SerializeField] private float artAngle;
    [Tooltip("Degrees per second. 0 = instant.")]
    [SerializeField, Min(0f)] private float turnSpeed;

    [Header("Debug")]
    [SerializeField] private PawnState state; // shown for watching, change it with SetState
    #endregion

    public virtual PawnAttribute GetAttribute() => attribute;

    #region Weapon Setup
    private PawnWeapon weapon;
    public Weapon CurrentWeapon { get; private set; }
    public PawnWeapon WeaponHandler => weapon;

    // Equips a runtime copy from the WeaponLibrary. Null removes the weapon.
    public void Init(Weapon newWeapon)
    {
        CurrentWeapon = newWeapon;
        if (weapon == null && !TryGetComponent(out weapon))
        {
            if (newWeapon == null) return;
            weapon = gameObject.AddComponent<PawnWeapon>();
        }
        weapon.Init(this, newWeapon);
    }

    public bool Reload() => weapon != null && CanAct && weapon.Reload();
    #endregion

    #region Commands
    // Controllers (player, AI) call the methods, child classes listen to the events.
    public event Action Attack1Deployed;
    public event Action Attack2Deployed;
    public event Action Skill1Deployed;
    public event Action Skill2Deployed;
    public event Action InteractDeployed;
    public event Action<Vector2> MoveCommanded;

    public void DeployAttack1() => Deploy(Attack1Deployed);
    public void DeployAttack2() => Deploy(Attack2Deployed);
    public void DeploySkill1() => Deploy(Skill1Deployed);
    public void DeploySkill2() => Deploy(Skill2Deployed);
    public void DeployInteraction() => Deploy(InteractDeployed);

    // Ignored while casting or dead.
    public void CommandMove(Vector2 direction)
    {
        if (direction == Vector2.zero || !CanMove) return;

        FaceDirection(direction);
        GFunctions.MoveThis(transform, direction, MoveSpeed);
        lastMoveTime = Time.time;
        RefreshState();
        UpdateLook();
        MoveCommanded?.Invoke(direction);
    }

    private void Deploy(Action deployed)
    {
        if (CanAct) deployed?.Invoke();
    }
    #endregion

    #region State
    public PawnState State => state;
    public event Action<PawnState, PawnState> StateChanged; // previous, next
    public event Action Died;

    public bool IsCasting => state == PawnState.Casting;
    public bool IsDead => state == PawnState.Dead;
    public bool IsInCombat => HasTarget;
    public bool IsMoving => Time.time - lastMoveTime <= 0.1f;
    public bool CanAct => isActiveAndEnabled && state != PawnState.Casting && state != PawnState.Dead;
    public bool CanMove => movable && CanAct;
    public float TimeInState => Time.time - stateStartTime;
    public float MoveSpeed => attribute.Speed;

    private float stateStartTime, lastMoveTime = float.NegativeInfinity;

    // False if nothing changed. Only Revive can leave Dead.
    public bool SetState(PawnState next)
    {
        if (state == next || state == PawnState.Dead) return false;
        ChangeState(next);
        return true;
    }

    // Changes on every cancel, so a running reload or skill can check it and stop.
    protected int ActionId { get; private set; }

    public void CancelAction()
    {
        ActionId++;
        if (IsCasting) EndCast();
    }

    public void Revive()
    {
        if (!IsDead) return;
        attribute.CurrentHP = attribute.HP_Max;
        ChangeState(PawnState.Idle);
    }

    protected virtual void OnStateChanged(PawnState previous, PawnState next) { }

    protected void EndCast()
    {
        if (IsCasting) ChangeState(FreeState());
    }

    private void ChangeState(PawnState next)
    {
        PawnState previous = state;
        state = next;
        stateStartTime = Time.time;

        OnStateChanged(previous, next);
        StateChanged?.Invoke(previous, next);
    }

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
        DropTarget();
        ChangeState(PawnState.Dead);
        Died?.Invoke();
    }
    #endregion

    #region Invincibility
    public bool IsDashInvincible { get; private set; }
    private float iFrameEndsAt;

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

    #region Weapon
    // 1 = normal. 1.3 = 30% faster fire rate.
    public float AttackSpeedMultiplier => Mathf.Max(0.1f, 1f + attribute.AttackSpeed);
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
    // Direction is the aim (any angle), used by slides and hit shapes.
    // LookDirection is where the body points: the target if there is one.
    public Vector2 Direction { get; private set; } = Vector2.right;
    public event Action<Vector2> DirectionChanged;

    // Direction1: the pawn's own current aim direction (alias of Direction).
    public Vector2 Direction1 => Direction;

    // Direction2: direction from this pawn toward its current target. Zero if there is none.
    public Vector2 Direction2 => HasTarget ? ((Vector2)CurrentTarget.bounds.center - Position).normalized : Vector2.zero;

    // Where the pawn looks: at the target if it has one (even while moving), else along Direction.
    public Vector2 LookDirection
    {
        get
        {
            // The aiming cursor comes first, then the target, then movement.
            if (aimPoint.HasValue && (aimPoint.Value - Position).sqrMagnitude > 0.01f)
                return (aimPoint.Value - Position).normalized;

            Vector2 toTarget = Direction2;
            return toTarget != Vector2.zero ? toTarget : Direction;
        }
    }

    private Vector2? aimPoint;

    public void SetAimPoint(Vector2 worldPoint)
    {
        aimPoint = worldPoint;
        UpdateLook();
    }

    public void ClearAimPoint() => aimPoint = null;

    // LookDirection snapped to 8 ways, e.g. to pick animations.
    public Direction8 Look { get; private set; } = Direction8.Right;
    public event Action<Direction8> LookChanged;

    private void UpdateLook()
    {
        Direction8 next = GFunctions.ToDirection8(LookDirection);
        if (next == Look) return;
        Look = next;
        LookChanged?.Invoke(next);
    }

    public float DirectionAngle => Mathf.Atan2(Direction.y, Direction.x) * Mathf.Rad2Deg;

    // Turns the aim. The body follows in LateUpdate.
    public void FaceDirection(Vector2 direction)
    {
        if (direction != Vector2.zero) SetAim(direction.normalized);
    }

    public void FacePoint(Vector2 point) => FaceDirection(point - Position);

    private void SetAim(Vector2 direction)
    {
        if (direction == Direction) return;
        Direction = direction;
        DirectionChanged?.Invoke(Direction);
    }

    // A point in front of the pawn, e.g. the muzzle.
    public Vector2 PointAhead(float distance) => Position + LookDirection * distance;
    #endregion

    #region Rotation
    private float pivotAngle;

    public Transform AimPivot => pivot != null ? pivot : transform;
    public float ArtAngle => artAngle;

    private float PivotGoal() => GFunctions.AngleOf(LookDirection); // full 360

    private void UpdateRotation(float dt)
    {
        if (IsDead) return;

        float goal = PivotGoal();
        pivotAngle = turnSpeed > 0f ? Mathf.MoveTowardsAngle(pivotAngle, goal, turnSpeed * dt) : goal;
        GFunctions.RotateTo(pivot != null ? pivot : transform, pivotAngle, artAngle);
    }
    #endregion

    #region Targeting
    // Manual only: AI or weapons call Scan() when they need a target.
    private Collider2D[] hitBuffer;
    private PawnAttribute currentAttribute;

    public Vector2 Position => transform.position;
    public Collider2D CurrentTarget { get; private set; }
    public bool HasTarget => CurrentTarget != null;
    public LayerMask EnemyLayer => enemyLayer;
    public float ScanRadius => scanRadius;

    public void SetEnemyLayer(LayerMask layer)
    {
        if (enemyLayer.value == layer.value) return;
        enemyLayer = layer;
        DropTarget();
    }

    // Targets the nearest enemy in range. False if there is none.
    public bool Scan()
    {
        if (IsDead) return false;
        if (hitBuffer == null || hitBuffer.Length != bufferSize) hitBuffer = new Collider2D[bufferSize];

        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(enemyLayer);
        int hits = Physics2D.OverlapCircle(Position, scanRadius, filter, hitBuffer);

        Collider2D nearest = null;
        PawnAttribute nearestAttribute = null;
        float best = float.PositiveInfinity;

        for (int i = 0; i < hits; i++)
        {
            PawnAttribute other = hitBuffer[i].GetComponentInParent<Hurtbox>()?.GetAttribute();
            if (other == null || other == attribute || !IsValidTarget(hitBuffer[i], other)) continue;

            float distance = SqrDistanceTo(hitBuffer[i]);
            if (distance >= best) continue;

            best = distance;
            nearest = hitBuffer[i];
            nearestAttribute = other;
        }

        Cache(nearest, nearestAttribute);
        return HasTarget;
    }

    // Lock on to a specific enemy. False if it can't be targeted.
    public bool SetTarget(Collider2D target)
    {
        if (target == null || IsDead) return false;

        PawnAttribute other = target.GetComponentInParent<Hurtbox>()?.GetAttribute();
        if (other == null || other == attribute || !IsValidTarget(target, other)) return false;

        Cache(target, other);
        return true;
    }

    public void DropTarget() => Cache(null, null);

    public float DistanceToTarget()
        => HasTarget ? Mathf.Sqrt(SqrDistanceTo(CurrentTarget)) : Mathf.Infinity;

    public bool IsTargetInRange(float range) => DistanceToTarget() <= range;

    private void Cache(Collider2D target, PawnAttribute other)
    {
        CurrentTarget = target;
        currentAttribute = other;
        RefreshState();
    }

    // Drops a target that died, was pooled or walked away.
    private void ValidateTarget()
    {
        if (currentAttribute != null && !IsValidTarget(CurrentTarget, currentAttribute)) DropTarget();
    }

    private bool IsValidTarget(Collider2D target, PawnAttribute other)
        => target != null
        && target.enabled
        && target.gameObject.activeInHierarchy
        && other.IsAlive
        && SqrDistanceTo(target) <= scanRadius * scanRadius;

    private float SqrDistanceTo(Collider2D target)
        => (target.ClosestPoint(Position) - Position).sqrMagnitude;
    #endregion

    #region Unity
    protected virtual void Awake() { }

    protected virtual void OnEnable()
    {
        attribute.Spawn();
        attribute.Body = transform;
        attribute.OnDamageTaken += CheckDeath;
        state = PawnState.Idle;
        stateStartTime = Time.time;
        lastMoveTime = float.NegativeInfinity;
        DropTarget();
        aimPoint = null;
        pivotAngle = PivotGoal();
        TickManager.AddTick(this);
        if (CurrentWeapon != null) Init(CurrentWeapon); // respawned
    }

    // After movement. Child classes must call base.LateTick(dt).
    public virtual void LateTick(float dt) => UpdateRotation(dt);

    protected virtual void OnDisable()
    {
        TickManager.RemoveTick(this);
        CancelAction();
        EndIFrames();
        ClearEffects(); // before Despawn, so effects can undo their bonuses
        DropTarget();
        attribute.OnDamageTaken -= CheckDeath;
        attribute.Despawn();
    }
    #endregion

    #region Tick
    // Child classes that override this must call base.Tick(dt).
    // Never scans, it only drops an invalid target.
    public virtual void Tick(float dt)
    {
        if (IsDashInvincible && Time.time >= iFrameEndsAt) EndIFrames();
        if (!IsDead) TickEffects(dt);
        ValidateTarget();
        UpdateState();
        if (IsDead) return;
        UpdateLook();
    }
    #endregion

    #region Debug
    // Yellow: scan range. Green: current direction (Direction1). Blue: direction to target (Direction2). Red: current target.
    protected virtual void OnDrawGizmosSelected()
    {
        Vector3 origin = transform.position;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(origin, scanRadius);

        Gizmos.color = Color.green;
        Gizmos.DrawLine(origin, origin + (Vector3)(Direction1 * 1.5f));

        if (CurrentTarget == null) return;

        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(origin, origin + (Vector3)(Direction2 * 1.5f));

        Gizmos.color = Color.red;
        Gizmos.DrawLine(origin, CurrentTarget.bounds.center);
    }

    [ContextMenu("Test/Scan")]
    private void TestScan()
    {
        if (Application.isPlaying) Debug.Log(Scan() ? $"Target: {CurrentTarget.name}" : "No target in range", this);
    }

    [ContextMenu("Test/Clear Effects")] private void TestClear() { if (Application.isPlaying) ClearEffects(); }
    #endregion
}