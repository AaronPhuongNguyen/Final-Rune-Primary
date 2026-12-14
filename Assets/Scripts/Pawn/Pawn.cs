using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Serialization;

public enum ControllerType { None, Player, AI }
public enum TargetPriority { Nearest, Farthest }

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

    [Header("Debug")]
    [FormerlySerializedAs("CanMoveAsDebugging")]
    [SerializeField] private bool debugMovement;

    public virtual PawnTemplate Template => template;
    public virtual PawnAttribute GetAttribute() => attribute;

    #region Commands
    // Controllers (player, AI) call the methods, child classes listen to the events.
    public event Action CorePassiveTriggered;
    public event Action BasicAttackDeployed;
    public event Action HeavyAttackDeployed;
    public event Action NormalSkillDeployed;
    public event Action BurstSkillDeployed;
    public event Action DashDeployed;
    public event Action InteractDeployed;
    public event Action<Vector2> MoveCommanded;

    // The pawn turns first, so listeners already read the new Direction.
    public void TriggerCorePassive() => CorePassiveTriggered?.Invoke();
    public void DeployBasicAttack() => Deploy(PawnAction.BasicAttack, BasicAttackDeployed);
    public void DeployHeavyAttack() => Deploy(PawnAction.HeavyAttack, HeavyAttackDeployed);
    public void DeployNormalSkill() => Deploy(PawnAction.NormalSkill, NormalSkillDeployed);
    public void DeployBurstSkill() => Deploy(PawnAction.BurstSkill, BurstSkillDeployed);
    public void DeployDash() => Deploy(PawnAction.Dash, DashDeployed);
    public void DeployInteraction() => Deploy(PawnAction.Interact, InteractDeployed);

    public void CommandMove(Vector2 direction)
    {
        if (!IsAimLocked) FaceDirection(direction);
        MoveCommanded?.Invoke(direction);
    }

    private void Deploy(PawnAction action, Action deployed)
    {
        if ((autoAimActions & action) != 0) AimAtTarget();
        deployed?.Invoke();
    }
    #endregion

    #region Direction
    public Vector2 Direction { get; private set; } = Vector2.right;
    public event Action<Vector2> DirectionChanged;

    public float DirectionAngle => Mathf.Atan2(Direction.y, Direction.x) * Mathf.Rad2Deg;
    public bool IsFacingRight => Direction.x >= 0f;
    public bool IsAimLocked => Time.time < aimLockedUntil;
    private float aimLockedUntil;

    public void FaceDirection(Vector2 direction)
    {
        if (direction == Vector2.zero) return;
        direction.Normalize();
        if (direction == Direction) return;

        Direction = direction;
        DirectionChanged?.Invoke(Direction);
    }

    public void FacePoint(Vector2 point) => FaceDirection(point - Position);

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
    protected Task<bool> ApproachTarget(Collider2D target, float maxTravel = Mathf.Infinity)
    {
        if (target == null) return SlideForward(Mathf.Min(whiffStep, maxTravel));

        FacePoint(target.bounds.center);
        float gap = Mathf.Max(0f, DistanceTo(target) - stopDistance);
        return SlideForward(Mathf.Min(gap * approachRatio, maxTravel));
    }

    // Slides along Direction and waits for it. False if cancelled or the pawn died.
    protected async Task<bool> SlideForward(float distance)
    {
        int id = ActionId;
        GFunctions.MoveThis(transform, Direction, distance / approachTime, MoveType.Slide, distance);

        float elapsed = 0f;
        do
        {
            await Task.Yield();
            if (this == null || !Application.isPlaying || id != ActionId) return false;
            elapsed += Time.deltaTime; // stays still during hit-stop
        }
        while (elapsed < approachTime);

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

    public void SetPriority(TargetPriority value) => priority = value;

    public void SetScanRadius(float radius)
    {
        scanRadius = Mathf.Max(0f, radius);
        ClearTargets();
    }

    // Turns toward the best target. False if there is none.
    public bool AimAtTarget()
    {
        if (!TryGetTarget(out Collider2D target)) return false;

        FacePoint(target.bounds.center);
        aimLockedUntil = Time.time + aimLockTime;
        return true;
    }

    // Picks by current distance from the last scan. Scans again only when off cooldown.
    public bool TryGetTarget(out Collider2D target)
    {
        if (Time.time >= nextScanTime) Scan();

        target = null;
        float best = 0f;

        for (int i = 0; i < targetCount; i++)
        {
            if (!IsValidTarget(targetColliders[i], targetAttributes[i])) continue;

            float distance = SqrDistanceTo(targetColliders[i]);
            bool better = priority == TargetPriority.Nearest ? distance < best : distance > best;
            if (target != null && !better) continue;

            target = targetColliders[i];
            best = distance;
        }

        CurrentTarget = target;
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
        CurrentTarget = null;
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
        ClearTargets();
        aimLockedUntil = 0f;
        MoveCommanded += MoveDebug;
        TickManager.AddTick(this);
    }

    protected virtual void OnDisable()
    {
        ActionId++;
        TickManager.RemoveTick(this);
        MoveCommanded -= MoveDebug;
        ClearTargets();
        attribute.Despawn();
    }
    #endregion

    #region Tick
    public virtual void Tick(float dt) { }
    #endregion

    #region Debug
    private void MoveDebug(Vector2 direction)
    {
        if (debugMovement)
            GFunctions.MoveThis(transform, direction, GetAttribute().Speed);
    }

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
    #endregion
}