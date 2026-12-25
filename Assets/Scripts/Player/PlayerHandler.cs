using System;
using UnityEngine;
using UnityEngine.Serialization;

[DefaultExecutionOrder(5)] // enables after pawns
public class PlayerHandler : MonoBehaviour
{
    #region Inspector
    [Header("Runtime")]
    [FormerlySerializedAs("Controlling")]
    [SerializeField] private Pawn controlling;

    [Header("Targeting")]
    [SerializeField] private LayerMask enemyLayer;

    [Header("Weapon")]
    [SerializeField] private WeaponLibrary weaponLibrary;
    [SerializeField, Min(0)] private int startingWeaponID;

    [Header("Spawning")]
    [Tooltip("Spawned here. Without one, the position of this object is used.")]
    [SerializeField] private Transform spawnPoint;
    [Tooltip("Spawned pawns go under this object. Empty = scene root.")]
    [SerializeField] private Transform spawnParent;
    [Tooltip("Spawned and controlled when the game starts with nothing to control.")]
    [SerializeField] private Pawn startingPrefab;
    [SerializeField] private bool followWithCamera = true;
    #endregion

    public Pawn Controlling => controlling;
    
    [field: NonSerialized]
    public Weapon CurrentWeapon { get; private set; }

    #region Weapon
    public bool SwitchWeapon(int id) => Equip(weaponLibrary != null ? weaponLibrary.CreateCopy(id) : null);

    private bool Equip(Weapon copy)
    {
        if (copy == null)
        {
            Debug.Log($"The Copy is null");
            return false;
        }
        CurrentWeapon = copy;
        if (controlling != null) controlling.Init(copy);
        Debug.Log("Copied");
        return true;
    }
    #endregion

    #region Possession
    // Switch the player to another pawn. Pass null to release control.
    public void Possess(Pawn pawn)
    {
        ReleasePawn();
        controlling = pawn;
        if (isActiveAndEnabled) TakeControl();
    }

    // Controls a pawn that is already in the scene, with camera follow.
    public bool PossessAndFollow(Pawn pawn)
    {
        if (pawn == null) return false;

        Possess(pawn);
        if (followWithCamera) CameraManager.SetFollowTarget(pawn.transform, true);
        return true;
    }

    public void SetEnemyLayer(LayerMask layer)
    {
        enemyLayer = layer;
        if (controlling != null) controlling.SetEnemyLayer(enemyLayer);
    }

    private void TakeControl()
    {
        Debug.LogWarning($"[PH] TakeControl: controlling={controlling}, weapon={(CurrentWeapon == null ? "none" : "exists")}", this);

        SetControllerType(ControllerType.Player);
        SetEnemyLayer(enemyLayer);
        if (controlling == null) return;

        if (CurrentWeapon == null) SwitchWeapon(startingWeaponID);
        else if (controlling.CurrentWeapon != CurrentWeapon) controlling.Init(CurrentWeapon);
    }

    private void ReleasePawn()
    {
        SetControllerType(ControllerType.None);
        if (controlling != null) controlling.ClearAimPoint();
    }

    private void SetControllerType(ControllerType type)
    {
        if (controlling != null) controlling.ControllerType = type;
    }
    #endregion

    #region Spawning
    private Vector3 SpawnPosition => spawnPoint != null ? spawnPoint.position : transform.position;

    // Creates an active, uncontrolled pawn (allies, summons). Null if there is no prefab.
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

        pawn.gameObject.SetActive(true); // an inactive prefab stays inactive otherwise
        pawn.enabled = true;
        return pawn;
    }

    // Spawns a pawn and controls it. replaceCurrent destroys the pawn controlled before.
    public Pawn SpawnAndPossess(Pawn prefab, Vector3? position = null, bool replaceCurrent = false)
    {
        Pawn previous = controlling;

        Pawn pawn = SpawnPawn(prefab, position);
        if (!PossessAndFollow(pawn)) return null;

        if (replaceCurrent && previous != null && previous != pawn) Destroy(previous.gameObject);
        return pawn;
    }
    #endregion

    #region Unity
    private void Awake()
    {
        if (weaponLibrary != null) weaponLibrary.Preload();
    }

    private void Start()
    {
        Debug.LogWarning($"[PH] Start: controlling={controlling}, prefab={startingPrefab}", this);
        if (controlling == null && startingPrefab != null) SpawnAndPossess(startingPrefab);
    }

    private void OnEnable()
    {
        TakeControl();
        GameInput.IsGotInput += HandleMove;
        GameInput.AimAtScreen += HandleAim;
        GameInput.AimToward += HandleAimDirection;
        GameInput.Attack1Cast += HandleAttack1;
        GameInput.Attack2Cast += HandleAttack2;
        GameInput.Skill1Cast += HandleSkill1;
        GameInput.Skill2Cast += HandleSkill2;
        GameInput.ReloadCast += HandleReload;
        GameInput.InteractCast += HandleInteract;
    }

    private void OnDisable()
    {
        GameInput.IsGotInput -= HandleMove;
        GameInput.AimAtScreen -= HandleAim;
        GameInput.AimToward -= HandleAimDirection;
        GameInput.Attack1Cast -= HandleAttack1;
        GameInput.Attack2Cast -= HandleAttack2;
        GameInput.Skill1Cast -= HandleSkill1;
        GameInput.Skill2Cast -= HandleSkill2;
        GameInput.ReloadCast -= HandleReload;
        GameInput.InteractCast -= HandleInteract;
        ReleasePawn();
    }
    #endregion

    #region Input Listeners
    private bool CanControl
        => controlling != null
        && controlling.isActiveAndEnabled
        && controlling.GetAttribute().IsAlive;

    private void HandleMove(Vector2 direction)
    {
        if (CanControl) controlling.CommandMove(direction);
    }

    private void HandleAim(Vector2 screenPosition)
    {
        Camera cam = Camera.main;
        if (CanControl && cam != null) controlling.SetAimPoint(cam.ScreenToWorldPoint(screenPosition));
    }

    private void HandleAimDirection(Vector2 direction)
    {
        if (!CanControl) return;
        if (direction == Vector2.zero) controlling.ClearAimPoint();
        else controlling.SetAimPoint(controlling.Position + direction * 5f);
    }

    private void HandleAttack1() { if (CanControl) controlling.DeployAttack1(); }
    private void HandleAttack2() { if (CanControl) controlling.DeployAttack2(); }
    private void HandleSkill1() { if (CanControl) controlling.DeploySkill1(); }
    private void HandleSkill2() { if (CanControl) controlling.DeploySkill2(); }
    private void HandleReload() { if (CanControl) controlling.Reload(); }
    private void HandleInteract() { if (CanControl) controlling.DeployInteraction(); }
    #endregion
}