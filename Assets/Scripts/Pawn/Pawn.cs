using System;
using UnityEngine;
using UnityEngine.Serialization;

public class Pawn : MonoBehaviour, ITick, Hurtbox
{
    [Header("Necessary")]
    [SerializeField] protected PawnTemplate template;
    [Tooltip("Used only when no template is assigned.")]
    [FormerlySerializedAs("Attribute")]
    [SerializeField] protected PawnAttribute attribute = new PawnAttribute();

    [Header("Debug")]
    [FormerlySerializedAs("CanMoveAsDebugging")]
    [SerializeField] private bool debugMovement;
    public ControllerType ControllerType;

    public virtual PawnTemplate Template => template;
    public virtual PawnAttribute GetAttribute() => attribute;

    #region Commands
    // Controllers (player, AI) call the methods, child classes listen to the events.
    public event Action BasicAttackDeployed;
    public event Action HeavyAttackDeployed;
    public event Action NormalSkillDeployed;
    public event Action BurstSkillDeployed;
    public event Action DashDeployed;
    public event Action InteractDeployed;
    public event Action<Vector2> MoveCommanded;

    public void DeployBasicAttack() => BasicAttackDeployed?.Invoke();
    public void DeployHeavyAttack() => HeavyAttackDeployed?.Invoke();
    public void DeployNormalSkill() => NormalSkillDeployed?.Invoke();
    public void DeployBurstSkill() => BurstSkillDeployed?.Invoke();
    public void DeployDash() => DashDeployed?.Invoke();
    public void DeployInteraction() => InteractDeployed?.Invoke();
    public void CommandMove(Vector2 direction) => MoveCommanded?.Invoke(direction);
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
        MoveCommanded += MoveDebug;
        TickManager.AddTick(this);
    }

    protected virtual void OnDisable()
    {
        TickManager.RemoveTick(this);
        MoveCommanded -= MoveDebug;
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
    #endregion
}
public enum ControllerType { None, Player, AI}