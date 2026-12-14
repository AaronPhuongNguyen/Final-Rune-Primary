using System.Threading.Tasks;
using UnityEngine;

public enum DummyMove { Strike, BackstepThrust, TripleJab, Spin }

public class DummyPawn : MonoBehaviour, ITick, Hurtbox
{
    [SerializeField] private PawnAttribute attribute = new PawnAttribute { BaseHP = 500f };

    [Header("Training")]
    [SerializeField] private bool immortal = true;       // refills instead of dying
    [SerializeField, Min(0f)] private float resetDelay = 3f;   // no hits this long = report + full heal
    [SerializeField, Min(0f)] private float respawnDelay = 2f; // only when not immortal
    [SerializeField] private bool logHits = true;

    [Header("Wander (test auto aim on a moving target)")]
    [SerializeField] private bool patrol;
    [SerializeField, Min(0f)] private float wanderRadius = 3f;
    [SerializeField] private float patrolSpeed = 2f;
    [SerializeField] private Vector2 idleTime = new Vector2(0.3f, 1.2f); // min, max

    [Header("Fight Back")]
    [SerializeField] private bool fightBack;
    [SerializeField] private LayerMask playerLayer;
    [SerializeField, Min(0f)] private float detectRadius = 6f;
    [SerializeField, Min(0f)] private float engageRange = 2f;  // walks closer until this near
    [SerializeField] private float attackDamage = 8f;
    [SerializeField, Min(0.1f)] private float attackInterval = 2f;
    [SerializeField, Min(0f)] private float windUpTime = 0.4f; // warning before each attack
    [SerializeField] private Color windUpColor = new Color(1f, 0.5f, 0.2f);

    private Collider2D[] colliders;
    private SpriteRenderer[] sprites;
    private Vector3 origin;
    private Color[] baseColors;
    private Vector2 wanderGoal, aim = Vector2.left;
    private float idleUntil, giveUpAt;
    private bool isActing;
    private int actionId; // raised to cancel a running attack
    private DummyMove lastMove;

    private float totalDamage, biggestHit, firstHitTime, lastHitTime, respawnAt, nextAttackTime;
    private int hitCount;

    public PawnAttribute GetAttribute() => attribute;

    #region Unity
    private void Awake()
    {
        colliders = GetComponentsInChildren<Collider2D>();
        sprites = GetComponentsInChildren<SpriteRenderer>();
        origin = transform.position;

        baseColors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) baseColors[i] = sprites[i].color;
    }

    private void OnEnable()
    {
        attribute.Spawn();
        attribute.OnTakeDamage += RecordHit;
        attribute.OnDamageTaken += CheckDeath;
        SetVisible(true);
        ResetMeter();
        PickWanderGoal();
        TickManager.AddTick(this);
    }

    private void OnDisable()
    {
        TickManager.RemoveTick(this);
        CancelAction();
        attribute.Despawn(); // also clears the listeners
    }

    // Runs when the component is first added in the editor.
    private void Reset()
    {
        if (GetComponentInChildren<Collider2D>() == null) gameObject.AddComponent<CircleCollider2D>();
    }
    #endregion

    #region Tick
    public void Tick(float dt)
    {
        if (!attribute.IsAlive)
        {
            if (Time.time >= respawnAt) Revive();
            return;
        }

        if (hitCount > 0 && Time.time - lastHitTime >= resetDelay) FinishCombo();
        if (isActing) return;

        if (fightBack && TryFindPlayer(out Vector2 player)) Engage(player);
        else if (patrol) Wander();
    }
    #endregion

    #region Wander
    // Walks to random points around its start position, resting in between.
    private void Wander()
    {
        if (Time.time < idleUntil) return;

        Vector2 toGoal = wanderGoal - (Vector2)transform.position;

        // The time limit stops it walking into something forever.
        if (toGoal.magnitude <= 0.1f || Time.time >= giveUpAt)
        {
            idleUntil = Time.time + Random.Range(idleTime.x, idleTime.y);
            PickWanderGoal();
            return;
        }

        GFunctions.MoveThis(transform, toGoal.normalized, patrolSpeed);
    }

    private void PickWanderGoal()
    {
        wanderGoal = (Vector2)origin + Random.insideUnitCircle * wanderRadius;
        float travel = Vector2.Distance(transform.position, wanderGoal);
        giveUpAt = Time.time + idleTime.y + travel / Mathf.Max(0.1f, patrolSpeed) + 1f;
    }
    #endregion

    #region Combat
    private bool TryFindPlayer(out Vector2 position)
    {
        Collider2D found = Physics2D.OverlapCircle(transform.position, detectRadius, playerLayer);
        position = found != null ? (Vector2)found.bounds.center : default;
        return found != null;
    }

    private void Engage(Vector2 player)
    {
        Vector2 toPlayer = player - (Vector2)transform.position;
        if (toPlayer != Vector2.zero) aim = toPlayer.normalized;

        if (toPlayer.magnitude > engageRange)
            GFunctions.MoveThis(transform, aim, patrolSpeed);
        else if (Time.time >= nextAttackTime)
            Perform(RandomMove());
    }

    // Never the same move twice in a row.
    private DummyMove RandomMove()
    {
        int count = System.Enum.GetValues(typeof(DummyMove)).Length;
        return (DummyMove)(((int)lastMove + Random.Range(1, count)) % count);
    }

    private async void Perform(DummyMove move)
    {
        if (isActing || !attribute.IsAlive) return;

        isActing = true;
        lastMove = move;
        int id = ++actionId;

        switch (move)
        {
            case DummyMove.Strike: await Strike(id); break;
            case DummyMove.BackstepThrust: await BackstepThrust(id); break;
            case DummyMove.TripleJab: await TripleJab(id); break;
            case DummyMove.Spin: await Spin(id); break;
        }

        if (id != actionId) return; // cancelled
        isActing = false;
        nextAttackTime = Time.time + attackInterval;
    }

    // The aim is locked during each wind up, so the player can dodge.
    private async Task Strike(int id)
    {
        if (!await WindUp(windUpTime, id)) return;
        if (!await Slide(aim, 0.5f, 0.08f, id)) return;

        HitCircle(Ahead(0.8f), 1f, attackDamage, EffectWeight.Light);
        await Wait(0.2f, id);
    }

    private async Task BackstepThrust(int id)
    {
        if (!await Slide(-aim, 1.5f, 0.15f, id)) return;
        if (!await WindUp(windUpTime, id)) return;

        Vector2 from = transform.position;
        if (!await Slide(aim, 3.5f, 0.12f, id)) return;

        // Everything along the thrust path is hit.
        Vector2 to = Ahead(0.8f);
        var results = AttackCaster.BoxAoE(attribute, attackDamage * 2f, DamageType.Magical,
            (from + to) * 0.5f, new Vector2(Vector2.Distance(from, to), 1f),
            Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg, playerLayer);

        if (results.Count > 0) CameraManager.Impact(EffectWeight.Medium);
        await Wait(0.4f, id); // recovery, a chance to punish
    }

    private async Task TripleJab(int id)
    {
        if (!await WindUp(windUpTime * 0.7f, id)) return;

        for (int i = 0; i < 3; i++)
        {
            if (!await Slide(aim, 0.4f, 0.08f, id)) return;
            HitCircle(Ahead(0.7f), 0.7f, attackDamage * 0.5f, EffectWeight.Light);
            if (!await Wait(0.15f, id)) return;
        }
    }

    private async Task Spin(int id)
    {
        if (!await WindUp(windUpTime * 1.5f, id)) return;

        HitCircle(transform.position, 2.2f, attackDamage * 1.5f, EffectWeight.Medium);
        await Wait(0.5f, id);
    }

    private Vector2 Ahead(float distance) => (Vector2)transform.position + aim * distance;

    private void HitCircle(Vector2 center, float radius, float damage, EffectWeight weight)
    {
        var results = AttackCaster.CircleAoE(attribute, damage, DamageType.Magical,
            center, radius, playerLayer);

        if (results.Count > 0) CameraManager.Impact(weight);
    }

    private async Task<bool> WindUp(float seconds, int id)
    {
        Tint(true);
        bool finished = await Wait(seconds, id);
        if (finished) Tint(false);
        return finished;
    }

    private Task<bool> Slide(Vector2 direction, float distance, float seconds, int id)
    {
        GFunctions.MoveThis(transform, direction, distance / seconds, MoveType.Slide, distance);
        return Wait(seconds, id);
    }

    // False if the attack was cancelled. Scaled time, so hit-stop pauses it.
    private async Task<bool> Wait(float seconds, int id)
    {
        float elapsed = 0f;
        do
        {
            await Task.Yield();
            if (this == null || !Application.isPlaying || id != actionId) return false;
            elapsed += Time.deltaTime;
        }
        while (elapsed < seconds);
        return true;
    }

    private void CancelAction()
    {
        actionId++;
        isActing = false;
        Tint(false);
    }

    private void Tint(bool warning)
    {
        for (int i = 0; i < sprites.Length; i++)
            if (sprites[i] != null) sprites[i].color = warning ? windUpColor : baseColors[i];
    }
    #endregion

    #region Damage
    private void RecordHit(ref DamageResult result)
    {
        if (hitCount == 0) firstHitTime = Time.time;
        lastHitTime = Time.time;
        hitCount++;
        totalDamage += result.FinalDamage;
        biggestHit = Mathf.Max(biggestHit, result.FinalDamage);

        if (logHits)
            Debug.Log($"{name}: hit {result.FinalDamage:0.#} {result.DamageCategory}" +
                      $" (raw {result.RawDamage:0.#})", this);
    }

    private void CheckDeath()
    {
        if (attribute.IsAlive) return;

        if (immortal)
        {
            attribute.CurrentHP = attribute.HP_Max;
            return;
        }

        CancelAction();
        FinishCombo();
        SetVisible(false);
        respawnAt = Time.time + respawnDelay;
    }

    private void FinishCombo()
    {
        if (hitCount > 0)
        {
            float duration = Mathf.Max(1f, lastHitTime - firstHitTime);
            Debug.Log($"{name}: {hitCount} hits, total {totalDamage:0}, biggest {biggestHit:0}, " +
                      $"DPS {totalDamage / duration:0.#}", this);
        }

        ResetMeter();
        if (attribute.IsAlive) attribute.CurrentHP = attribute.HP_Max;
    }

    private void ResetMeter()
    {
        hitCount = 0;
        totalDamage = biggestHit = 0f;
    }

    private void Revive()
    {
        attribute.Spawn();
        SetVisible(true);
        ResetMeter();
    }

    private void SetVisible(bool visible)
    {
        foreach (var col in colliders) col.enabled = visible;
        foreach (var sprite in sprites) sprite.enabled = visible;
    }
    #endregion

    #region Tests
    [ContextMenu("Test/Reset Dummy")]
    private void TestReset()
    {
        if (!Application.isPlaying) return;
        CancelAction();

        // A teleport also cancels a running slide.
        Vector2 home = origin - transform.position;
        GFunctions.MoveThis(transform, home, type: MoveType.Teleport, range: home.magnitude);

        Revive();
        PickWanderGoal();
    }

    [ContextMenu("Test/Take 50 Damage")]
    private void TestHit()
    {
        if (Application.isPlaying)
            AttackCaster.Caster(null, attribute, 50f, DamageType.Magical, transform.position);
    }

    [ContextMenu("Test/Kill")]
    private void TestKill()
    {
        if (!Application.isPlaying) return;
        immortal = false;
        attribute.DecreaseHP(attribute.CurrentHP);
    }

    [ContextMenu("Test/Toggle Immortal")] private void TestImmortal() => immortal = !immortal;
    [ContextMenu("Test/Toggle Wander")] private void TestPatrol() => patrol = !patrol;
    [ContextMenu("Test/Toggle Fight Back")] private void TestFightBack() => fightBack = !fightBack;

    [ContextMenu("Test/Move/Strike")] private void TestStrike() => TestMove(DummyMove.Strike);
    [ContextMenu("Test/Move/Backstep Thrust")] private void TestThrust() => TestMove(DummyMove.BackstepThrust);
    [ContextMenu("Test/Move/Triple Jab")] private void TestJab() => TestMove(DummyMove.TripleJab);
    [ContextMenu("Test/Move/Spin")] private void TestSpin() => TestMove(DummyMove.Spin);

    // Works even with Fight Back off. Aims at the player if one is in range.
    private void TestMove(DummyMove move)
    {
        if (!Application.isPlaying) return;
        if (TryFindPlayer(out Vector2 player)) aim = (player - (Vector2)transform.position).normalized;
        Perform(move);
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying ? origin : transform.position;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(center, wanderRadius);
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, detectRadius);
    }
    #endregion
}