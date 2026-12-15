using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;

[DefaultExecutionOrder(50)]
public class PlayerHandler : MonoBehaviour, ITick
{
    [Header("Runtime")]
    [FormerlySerializedAs("Controlling")]
    [SerializeField] private Pawn controlling;

    [Header("Targeting")]
    [SerializeField] private LayerMask enemyLayer;

    [Header("Bindings")]
    [SerializeField] private KeyMapBinding keys = new KeyMapBinding();

    public Pawn Controlling => controlling;

    private float dashHeldTime;
    private bool sprintRequested; // one try per key press

    #region Possession
    // Switch the player to another pawn. Pass null to release control.
    public void Possess(Pawn pawn)
    {
        ResetSprint();
        SetControllerType(ControllerType.None);
        controlling = pawn;
        if (isActiveAndEnabled) TakeControl();
    }

    public void SetEnemyLayer(LayerMask layer)
    {
        enemyLayer = layer;
        if (controlling != null) controlling.SetEnemyLayer(enemyLayer);
    }

    private void TakeControl()
    {
        SetControllerType(ControllerType.Player);
        if (controlling != null) controlling.SetEnemyLayer(enemyLayer);
    }

    private void SetControllerType(ControllerType type)
    {
        if (controlling != null) controlling.ControllerType = type;
    }
    #endregion

    #region Unity & Tick
    private void OnEnable()
    {
        TakeControl();
        TickManager.AddTick(this);
    }

    private void OnDisable()
    {
        TickManager.RemoveTick(this);
        ResetSprint();
        SetControllerType(ControllerType.None);
    }

    public void Tick(float dt)
    {
        if (!CanControl())
        {
            ResetSprint();
            return;
        }

        HandleSprint(dt); // before movement, so the speed applies this frame
        HandleMovement();
        HandleCombat();
        HandleInteraction();
    }

    private bool CanControl()
        => controlling != null
        && controlling.isActiveAndEnabled
        && controlling.GetAttribute().IsAlive;
    #endregion

    #region Control & Input
    private void HandleSprint(float dt)
    {
        if (!IsDashHeld())
        {
            ResetSprint();
            return;
        }

        dashHeldTime += dt;
        if (sprintRequested || dashHeldTime < controlling.SprintHoldTime) return;

        sprintRequested = true; // running out of stamina needs a new press
        controlling.DeploySprint();
    }

    private void ResetSprint()
    {
        dashHeldTime = 0f;
        sprintRequested = false;
        if (controlling != null) controlling.StopSprint();
    }

    private bool IsDashHeld() => Input.GetKey(keys.DashKey) || Input.GetKey(keys.DashKey2);

    private void HandleMovement()
    {
        Vector2 move = GameInput.GetVector2Input();
        if (move != Vector2.zero) controlling.CommandMove(move);

        // Sent after movement, so a dash can use the latest direction.
        if (Input.GetKeyDown(keys.DashKey) || Input.GetKeyDown(keys.DashKey2))
            controlling.DeployDash();
    }

    private void HandleCombat()
    {
        // Clicks on UI must not attack.
        if (!IsPointerOverUI())
        {
            if (Input.GetMouseButtonDown(keys.BasicAttackMouseIndex)) controlling.DeployBasicAttack();
            if (Input.GetMouseButtonDown(keys.HeavyAttackMouseIndex)) controlling.DeployHeavyAttack();
        }

        if (Input.GetKeyDown(keys.NormalSkillKey)) controlling.DeployNormalSkill();
        if (Input.GetKeyDown(keys.BurstSkillKey)) controlling.DeployBurstSkill();
    }

    private void HandleInteraction()
    {
        if (Input.GetKeyDown(keys.InteractKey)) controlling.DeployInteraction();
    }

    private static bool IsPointerOverUI()
        => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    #endregion
}

[Serializable]
public class KeyMapBinding
{
    public int BasicAttackMouseIndex = 0;
    public int HeavyAttackMouseIndex = 1;
    public KeyCode DashKey = KeyCode.LeftShift;
    public KeyCode DashKey2 = KeyCode.RightShift;
    public KeyCode NormalSkillKey = KeyCode.E;
    public KeyCode BurstSkillKey = KeyCode.R;
    public KeyCode InteractKey = KeyCode.F;
}