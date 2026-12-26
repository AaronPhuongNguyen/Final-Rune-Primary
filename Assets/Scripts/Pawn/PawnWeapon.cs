using System;
using System.Collections.Generic;
using UnityEngine;

// Passive: does nothing until Pawn.Init calls Init.
[DefaultExecutionOrder(200)]
public class PawnWeapon : MonoBehaviour, ITick, ILateTick
{
    #region Inspector
    [Header("Weapon Visual")]
    [Tooltip("Empty = one is created under the pawn's aim pivot.")]
    [SerializeField] private SpriteRenderer weaponRenderer;
    [Tooltip("Distance from the pivot, for a created renderer.")]
    [SerializeField] private float holdDistance = 0.4f;

    [Header("Bullet")]
    [SerializeField] private BulletVisual bulletPrefab;
    [Tooltip("Walls and cover. Enemies come from the pawn's enemy layer.")]
    [SerializeField] private LayerMask obstacleLayer;
    [SerializeField, Min(0f)] private float muzzleOffset = 0.6f;
    [Tooltip("Hit delay in seconds at MuzzleVelocity 150.")]
    [SerializeField, Min(0f)] private float delayTime = 0.2f;
    [SerializeField, Min(1f)] private float maxRangeMultiplier = 2f;

    [Header("Spread (degrees)")]
    [SerializeField, Min(0f)] private float spreadPerShot = 0.6f;
    [SerializeField, Min(0f)] private float maxBloom = 6f;
    [SerializeField, Min(0f)] private float recoverPerSecond = 20f;
    [Tooltip("Pause after the last shot before accuracy recovers.")]
    [SerializeField, Min(0f)] private float recoveryDelay = 0.08f;
    [Tooltip("Widest spread at 0 Precision. Higher Precision shrinks it.")]
    [SerializeField, Min(0f)] private float maxSpreadAngle = 10f;
    [Tooltip("0 = fixed sway pattern, 1 = fully random.")]
    [SerializeField, Range(0f, 1f)] private float randomness = 0.25f;
    [Tooltip("How fast the sway moves side to side, per shot.")]
    [SerializeField, Min(0f)] private float swayStep = 0.7f;
    #endregion

    #region Final Values
    public readonly AttributeAmplification Damage_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification Precision_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification Stability_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification EffectiveRange_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification Manipulation_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification ReloadingTime_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification Magazine_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification RPM_Ampl = new AttributeAmplification();
    public readonly AttributeAmplification MuzzleVelocity_Ampl = new AttributeAmplification();

    public float Damage => Mathf.Max(0f, Final(Current.Damage, Damage_Ampl));
    public float Precision => Mathf.Clamp(Final(Current.Precision, Precision_Ampl), 0.01f, 1f);
    public float Stability => Mathf.Max(0.1f, Final(Current.Stability, Stability_Ampl));
    public float EffectiveRange => Mathf.Max(0.1f, Final(Current.EffectiveRange, EffectiveRange_Ampl));
    public float Manipulation => Mathf.Max(0.1f, Final(Current.Manipulation, Manipulation_Ampl));
    public float ReloadingTime => Mathf.Max(0f, Final(Current.ReloadingTime, ReloadingTime_Ampl)) / Manipulation;
    public int MaxMagazine => Mathf.Max(1, Mathf.RoundToInt(Final(Current.MaxMagazine, Magazine_Ampl)));
    public float RPM => Mathf.Max(1f, Final(Current.RPM, RPM_Ampl) * owner.AttackSpeedMultiplier);
    public float MuzzleVelocity => Mathf.Max(1f, Final(Current.MuzzleVelocity, MuzzleVelocity_Ampl));
    public float HitDelay => delayTime * 150f / MuzzleVelocity;

    // 0 on the first shot, grows slowly at first, then faster, up to the maximum.
    public float SpreadAngle
    {
        get
        {
            float t = maxBloom > 0f ? bloom / maxBloom : 1f;
            return maxSpreadAngle * (1f - Precision) * t * t;
        }
    }

    private static float Final(float value, AttributeAmplification a)
        => (value + a.FlatBonus + value * a.PercentBonus) * (1f + a.TotalBonus);
    #endregion

    #region State
    [field: NonSerialized] // stays null across a script reload
    public Weapon Current { get; private set; }
    public int Ammo { get; private set; }
    public bool IsReloading { get; private set; }
    public float ReloadProgress => IsReloading ? 1f - reloadLeft / Mathf.Max(0.01f, reloadDuration) : 0f;

    public event Action<float> Shot;           // recoil strength, for camera shake
    public event Action<int, int> AmmoChanged; // current, max
    public event Action ReloadStarted, ReloadFinished;
    public event Action<DamageResult> Hit;

    private struct PendingHit
    {
        public ShotHit Shot;
        public float TimeLeft, Damage, Range;
    }

    private Pawn owner;
    private AudioEmitter emitter;
    private float cooldown, reloadLeft, reloadDuration, bloom, carryBonus, idleTime;
    private int burstShot;
    private float swaySide = 1f;
    private AttributeAmplification carryTarget;
    private CameraManager cam => CameraManager.instance;

    private readonly List<PendingHit> pending = new List<PendingHit>();
    private readonly Stack<BulletVisual> pool = new Stack<BulletVisual>();
    private readonly List<BulletVisual> flying = new List<BulletVisual>();
    private BulletVisual pooledPrefab;
    #endregion

    #region Init
    // Safe to call again, e.g. to switch weapon or after a respawn.
    public void Init(Pawn pawn, Weapon weapon)
    {
        Shutdown();
        if (pawn == null || weapon == null) return;

        owner = pawn;
        Current = weapon;
        if (!TryGetComponent(out emitter)) emitter = gameObject.AddComponent<AudioEmitter>();

        BulletVisual wanted = weapon.BulletPrefab != null ? weapon.BulletPrefab : bulletPrefab;
        if (wanted != pooledPrefab) ClearPool();
        pooledPrefab = wanted;

        Current.Preload();
        ShowVisual();
        Ammo = MaxMagazine;
        cooldown = bloom = idleTime = 0f;

        // Manipulation below 1 slows the carrier, above 1 speeds it up.
        carryTarget = owner.GetAttribute().Speed_Ampl;
        carryBonus = Manipulation - 1f;
        carryTarget.TotalBonus += carryBonus;

        PrewarmBullets();
        owner.Attack1Deployed += HandleAttack;
        owner.Died += CancelReload;
        Shot += ShakeAfterShot;

        if (enabled) TickManager.AddTick(this); // not isActiveAndEnabled: false during a respawn
        AmmoChanged?.Invoke(Ammo, MaxMagazine);
    }

    public void Shutdown()
    {
        TickManager.RemoveTick(this);
        HideVisual();
        CancelReload();
        pending.Clear();
        for (int i = flying.Count - 1; i >= 0; i--) Return(flying[i]);

        Shot -= ShakeAfterShot; // otherwise every Init adds another shake
        if (owner != null)
        {
            owner.Attack1Deployed -= HandleAttack;
            owner.Died -= CancelReload;
        }
        if (carryTarget != null) carryTarget.TotalBonus -= carryBonus;
        carryTarget = null;
        owner = null;
    }

    private void OnDisable() => Shutdown();
    private void OnDestroy() => ClearPool();
    #endregion

    #region Visual
    private void ShowVisual()
    {
        if (Current == null || Current.VisualSprite == null) return; // stays hidden
        if (weaponRenderer == null) weaponRenderer = CreateRenderer();

        weaponRenderer.sprite = Current.VisualSprite;
        weaponRenderer.enabled = true;
        FlipVisual();
    }

    // flipY, not flipX: the gun is already rotated to the aim, it is only upside down on the left.
    private void FlipVisual()
    {
        if (weaponRenderer == null || owner == null) return;

        float x = owner.LookDirection.x;
        if (Mathf.Abs(x) > 0.05f) weaponRenderer.flipY = x < 0f; // no flicker when aiming up or down
    }

    public void LateTick(float dt) => FlipVisual();

    private void HideVisual()
    {
        if (weaponRenderer == null) return;
        weaponRenderer.enabled = false;
        weaponRenderer.sprite = null;
    }

    // The weapon sprite should point right.
    private SpriteRenderer CreateRenderer()
    {
        SpriteRenderer body = GetComponentInChildren<SpriteRenderer>(); // looked up before adding ours

        var child = new GameObject("WeaponVisual");
        child.layer = gameObject.layer;
        child.transform.SetParent(owner.AimPivot, false);
        child.transform.localPosition = GFunctions.DirectionOf(owner.ArtAngle) * holdDistance;
        child.transform.localRotation = Quaternion.Euler(0f, 0f, owner.ArtAngle);

        var created = child.AddComponent<SpriteRenderer>();
        if (body != null) // draw above the body
        {
            created.sortingLayerID = body.sortingLayerID;
            created.sortingOrder = body.sortingOrder + 1;
        }
        return created;
    }
    #endregion

    #region Shooting
    private void HandleAttack() => TryShoot();

    // Fires one bullet if the gun is ready. Call every frame for automatic fire.
    public bool TryShoot()
    {
        if (owner == null || !owner.CanAct || IsReloading || cooldown > 0f) return false;
        if (Ammo <= 0)
        {
            Reload();
            return false;
        }

        cooldown += 60f / RPM;
        Ammo--;
        idleTime = 0f;

        Vector2 direction = GFunctions.DirectionOf(
            GFunctions.AngleOf(owner.LookDirection) + NextSpreadOffset());
        bloom = Mathf.Min(maxBloom, bloom + spreadPerShot / Stability);

        Fire(direction);

        if (Current.ShootingSound != null) emitter.PlaySfx(Current.ShootingSound);
        Shot?.Invoke(1f / Stability);
        AmmoChanged?.Invoke(Ammo, MaxMagazine);
        if (Ammo <= 0) Reload();
        return true;
    }

    // Smooth sway from side to side, plus a little noise. Never exceeds SpreadAngle.
    private float NextSpreadOffset()
    {
        if (bloom <= 0f) // fully recovered: new burst
        {
            burstShot = 0;
            swaySide = RNG.GetFloat(-1f, 1f) < 0f ? -1f : 1f;
        }

        float sway = Mathf.Sin(burstShot++ * swayStep) * swaySide;
        float noise = (RNG.GetFloat(-1f, 1f) + RNG.GetFloat(-1f, 1f)) * 0.5f; // mostly near 0
        return SpreadAngle * Mathf.Lerp(sway, noise, randomness);
    }

    private void Fire(Vector2 direction)
    {
        float range = EffectiveRange;
        ShotHit shot = AttackCaster.Trace(owner.GetAttribute(), owner.Position, direction,
            range * maxRangeMultiplier, owner.EnemyLayer, obstacleLayer);

        // Damage and range are fixed at the moment of firing.
        var hit = new PendingHit { Shot = shot, TimeLeft = HitDelay, Damage = Damage, Range = range };
        if (shot.Victim != null) pending.Add(hit);

        if (pooledPrefab == null) return;
        BulletVisual bullet = pool.Count > 0 ? pool.Pop() : Instantiate(pooledPrefab);
        flying.Add(bullet);

        // A target closer than the muzzle must not make the bullet fly backwards.
        Vector2 muzzle = owner.Position + direction * Mathf.Min(muzzleOffset, shot.Distance);
        bullet.Launch(muzzle, shot.Point, HitDelay, Return);
    }
    #endregion

    #region Reloading
    public bool Reload()
    {
        if (owner == null || owner.IsDead || IsReloading || Ammo >= MaxMagazine) return false;

        IsReloading = true;
        reloadLeft = reloadDuration = ReloadingTime;
        if (Current.ReloadingSound != null) emitter.PlaySfxFitted(Current.ReloadingSound, RNG.GetFloat(0.1f,0.3f) + reloadDuration);
        ReloadStarted?.Invoke();
        return true;
    }

    public void CancelReload() => IsReloading = false;

    private void FinishReload()
    {
        IsReloading = false;
        Ammo = MaxMagazine;
        AmmoChanged?.Invoke(Ammo, MaxMagazine);
        ReloadFinished?.Invoke();
    }
    #endregion

    #region Tick
    public void Tick(float dt)
    {
        if (owner == null) return;

        cooldown = Mathf.Max(cooldown - dt, -dt); // keeps the true RPM at any frame rate

        // Recover only after the player stops shooting.
        idleTime += dt;
        if (idleTime > 60f / RPM + recoveryDelay)
            bloom = Mathf.MoveTowards(bloom, 0f, recoverPerSecond * Stability * dt);

        if (IsReloading && (reloadLeft -= dt) <= 0f) FinishReload();

        for (int i = pending.Count - 1; i >= 0; i--)
        {
            if (i >= pending.Count) continue; // a Hit listener may clear the list
            PendingHit hit = pending[i];
            hit.TimeLeft -= dt;
            if (hit.TimeLeft > 0f)
            {
                pending[i] = hit;
                continue;
            }

            pending.RemoveAt(i);
            DamageResult result = AttackCaster.BulletCaster(owner.GetAttribute(), hit.Shot, hit.Damage, hit.Range);
            if (result.Victim != null) Hit?.Invoke(result);
            if (owner == null) return; // a listener may have switched us off
        }
    }
    #endregion

    #region Pool
    private void Return(BulletVisual bullet)
    {
        flying.Remove(bullet);
        if (bullet == null) return;
        bullet.gameObject.SetActive(false);
        pool.Push(bullet);
    }

    // Created now, so the first burst doesn't Instantiate while firing.
    private void PrewarmBullets()
    {
        if (pooledPrefab == null)
        {
            Debug.LogWarning($"{name}: no BulletVisual for {Current.Name}.", this);
            return;
        }

        int needed = Mathf.Min(32, Mathf.CeilToInt(HitDelay * RPM / 60f) + 2);
        while (pool.Count + flying.Count < needed)
        {
            BulletVisual bullet = Instantiate(pooledPrefab);
            bullet.gameObject.SetActive(false);
            pool.Push(bullet);
        }
    }

    private void ClearPool()
    {
        foreach (var bullet in pool)
            if (bullet != null) Destroy(bullet.gameObject);
        pool.Clear();
    }
    #endregion

    #region Misc
    private void ShakeAfterShot(float v)
    {
        if (cam == null) return;
        CameraManager.Shake(0.3f * v);
    }
    #endregion
}