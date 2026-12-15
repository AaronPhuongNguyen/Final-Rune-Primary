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

    [Header("Spawning")]
    [Tooltip("Spawned here. Without one, the position of this object is used.")]
    [SerializeField] private Transform spawnPoint;
    [Tooltip("Spawned pawns go under this object. Empty = scene root.")]
    [SerializeField] private Transform spawnParent;
    [Tooltip("Spawned and controlled when the game starts with nothing to control.")]
    [SerializeField] private Pawn startingPrefab;
    [SerializeField] private bool followWithCamera = true;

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

    #region Spawning
    private Vector3 SpawnPosition => spawnPoint != null ? spawnPoint.position : transform.position;

    // Creates a pawn from a prefab and makes sure it is active. It is not controlled.
    // Good for allies and summons. Null if there was nothing to spawn.
    public Pawn SpawnPawn(Pawn prefab, Vector3? position = null, Quaternion? rotation = null,
        Transform parent = null)
    {
        if (prefab == null)
        {
            Debug.LogWarning($"{name}: no Pawn prefab to spawn.", this);
            return null;
        }

        Pawn pawn = Instantiate(prefab, position ?? SpawnPosition, rotation ?? Quaternion.identity,
            parent != null ? parent : spawnParent);
        if (pawn == null) return null;

        if (!pawn.gameObject.activeSelf) pawn.gameObject.SetActive(true); // an inactive prefab stays inactive
        if (!pawn.enabled) pawn.enabled = true;
        return pawn;
    }

    // Spawns a pawn, then the player controls it. replaceCurrent destroys the pawn controlled before.
    public Pawn SpawnAndPossess(Pawn prefab, Vector3? position = null, bool replaceCurrent = false)
    {
        Pawn previous = controlling;

        Pawn pawn = SpawnPawn(prefab, position);
        if (pawn == null) return null;

        Possess(pawn);
        if (followWithCamera) CameraManager.SetFollowTarget(pawn.transform, true);

        if (replaceCurrent && previous != null && previous != pawn) Destroy(previous.gameObject);
        return pawn;
    }

    // Controls a pawn that is already in the scene, with the same camera follow.
    public bool PossessAndFollow(Pawn pawn)
    {
        if (pawn == null) return false;

        Possess(pawn);
        if (followWithCamera) CameraManager.SetFollowTarget(pawn.transform, true);
        return true;
    }
    #endregion

    #region Unity & Tick
    private void Start()
    {
        if (controlling == null && startingPrefab != null) SpawnAndPossess(startingPrefab);
    }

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