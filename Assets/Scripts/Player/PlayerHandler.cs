using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;

[DefaultExecutionOrder(50)]
public class PlayerHandler : MonoBehaviour, ITick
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

    [Header("Bindings")]
    [SerializeField] private KeyMapBinding keys = new KeyMapBinding();
    #endregion

    public Pawn Controlling => controlling;
    public Weapon CurrentWeapon { get; private set; } // own copy, kept until switched

    #region Weapon
    public bool SwitchWeapon(int id) => Equip(weaponLibrary != null ? weaponLibrary.CreateCopy(id) : null);
    public bool SwitchWeapon(string weaponName)
        => Equip(weaponLibrary != null ? weaponLibrary.CreateCopy(weaponName) : null);

    private bool Equip(Weapon copy)
    {
        if (copy == null) return false;
        CurrentWeapon = copy;
        if (controlling != null) controlling.Init(copy);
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

    #region Unity & Tick
    private void Awake()
    {
        if (weaponLibrary != null) weaponLibrary.Preload();
    }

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
        ReleasePawn();
    }

    public void Tick(float dt)
    {
        if (!CanControl()) return;

        HandleMovement();
        HandleAim();
        HandleCombat();
        HandleInteraction();
    }

    private bool CanControl()
        => controlling != null
        && controlling.isActiveAndEnabled
        && controlling.GetAttribute().IsAlive;
    #endregion

    #region Input
    private void HandleMovement()
    {
        Vector2 move = GameInput.GetVector2Input();
        if (move != Vector2.zero) controlling.CommandMove(move);
    }

    private void HandleAim()
    {
        Camera cam = Camera.main;
        if (cam != null) controlling.SetAimPoint(cam.ScreenToWorldPoint(Input.mousePosition));
    }

    private void HandleCombat()
    {
        // Clicks on UI must not attack.
        if (!IsPointerOverUI())
        {
            if (GameInput.GetMouseHeld(keys.Attack1MouseIndex)) controlling.DeployAttack1(); // automatic fire
            if (GameInput.GetMouseClick(keys.Attack2MouseIndex)) controlling.DeployAttack2();
        }

        if (Input.GetKeyDown(keys.ReloadKey)) controlling.Reload();
        if (GameInput.GetKeyClick(keys.Skill1Key, keys.Skill1NumpadKey)) controlling.DeploySkill1();
        if (GameInput.GetKeyClick(keys.Skill2Key, keys.Skill2NumpadKey)) controlling.DeploySkill2();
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
    [FormerlySerializedAs("BasicAttackMouseIndex")] public int Attack1MouseIndex = 0; // left mouse
    [FormerlySerializedAs("HeavyAttackMouseIndex")] public int Attack2MouseIndex = 1; // right mouse
    public KeyCode Skill1Key = KeyCode.Alpha1;
    public KeyCode Skill1NumpadKey = KeyCode.Keypad1;
    public KeyCode Skill2Key = KeyCode.Alpha2;
    public KeyCode Skill2NumpadKey = KeyCode.Keypad2;
    public KeyCode ReloadKey = KeyCode.R;
    public KeyCode InteractKey = KeyCode.F;
}