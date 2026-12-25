using UnityEngine;
using System.Collections.Generic;

// Where a bullet will end up. Victim == null means a wall or nothing.
public struct ShotHit
{
    public PawnAttribute Victim;
    public Vector2 Point;
    public float Distance;
}

public static class AttackCaster
{
    #region Caster
    // Direct hit, also useful for debugging. Attacker can be null (traps, tests).
    // A damage popup appears only if hitPoint is given.
    public static DamageResult Caster(PawnAttribute attacker, PawnAttribute victim, float damage, DamageType type,
        Vector3? hitPoint = null)
    {
        if (victim == null || !victim.IsAlive) return default;

        var result = new DamageResult
        {
            RawDamage = damage,
            DamageCategory = type,
            Attacker = attacker,
            Victim = victim,
            hitpoint = hitPoint
        };

        if (victim.IsInvincible) return result; // FinalDamage stays 0

        GFunctions.CalculateDamage(ref result, type, attacker, victim);

        // Listeners may change FinalDamage (shield passives, extra effects, etc.)
        attacker?.OnDealDamage?.Invoke(ref result);
        victim.OnTakeDamage?.Invoke(ref result);

        float dealt = victim.TakeDamage(result.FinalDamage);
        if (hitPoint.HasValue) PopUpManager.ShowDamage(result, hitPoint.Value);
        ApplyLifesteal(attacker, type, dealt);
        return result;
    }

    // For OnTriggerEnter2D, grenades, melee...
    public static DamageResult Caster(PawnAttribute attacker, Collider2D target, float damage,
        DamageType type = DamageType.Physical)
        => target != null && TryGetTarget(target, attacker, out var victim)
            ? Caster(attacker, victim, damage, type, target.bounds.center)
            : default;
    #endregion

    #region Bullets
    // Full damage up to effectiveRange, then damage * range / (range + distance).
    public static float Falloff(float damage, float distance, float effectiveRange)
        => distance <= effectiveRange ? damage : damage * (effectiveRange / (effectiveRange + distance));

    // Finds what a bullet would hit without damaging it, so the damage can come later.
    public static ShotHit Trace(PawnAttribute attacker, Vector2 origin, Vector2 direction, float range,
        LayerMask enemies, LayerMask obstacles)
    {
        direction = direction.normalized;

        foreach (var hit in Physics2D.RaycastAll(origin, direction, range, enemies | obstacles))
        {
            if (TryGetTarget(hit.collider, attacker, out var victim))
                return new ShotHit { Victim = victim, Point = hit.point, Distance = hit.distance };

            // Triggers and corpses don't stop bullets.
            bool solid = !hit.collider.isTrigger && (obstacles.value & (1 << hit.collider.gameObject.layer)) != 0;
            if (solid) return new ShotHit { Point = hit.point, Distance = hit.distance };
        }

        return new ShotHit { Point = origin + direction * range, Distance = range };
    }

    public static DamageResult BulletCaster(PawnAttribute attacker, in ShotHit shot, float damage,
        float effectiveRange, DamageType type = DamageType.Physical)
        => Caster(attacker, shot.Victim, Falloff(damage, shot.Distance, effectiveRange), type, shot.Point);

    // Instant bullet.
    public static DamageResult BulletCaster(PawnAttribute attacker, float damage, Vector2 origin,
        Vector2 direction, float effectiveRange, float maxRange, LayerMask enemies, LayerMask obstacles,
        DamageType type = DamageType.Physical)
    {
        ShotHit shot = Trace(attacker, origin, direction, maxRange, enemies, obstacles);
        return BulletCaster(attacker, shot, damage, effectiveRange, type);
    }
    #endregion

    #region Support
    // Returns the HP really restored. The healer's efficiency applies; healer can be null.
    public static float HealCaster(PawnAttribute healer, PawnAttribute target, float amount,
        Vector3? hitPoint = null)
    {
        if (target == null || !target.IsAlive || amount <= 0f) return 0f;

        float before = target.CurrentHP;
        target.IncreaseHP(amount * (1f + (healer?.HealingEfficiency ?? 0f)));
        float healed = target.CurrentHP - before; // 0 at full HP

        if (healed > 0f)
        {
            if (hitPoint == null && target.Body != null) hitPoint = target.Body.position;
            if (hitPoint.HasValue) PopUpManager.ShowHeal(healed, hitPoint.Value);
        }
        return healed;
    }

    // Returns the shield added.
    public static float ShieldCaster(PawnAttribute caster, PawnAttribute target, float amount)
    {
        if (target == null || !target.IsAlive || amount <= 0f) return 0f;

        float before = target.CurrentShield;
        target.IncreaseShield(amount * (1f + (caster?.ShieldingEfficiency ?? 0f)));
        return target.CurrentShield - before;
    }

    private static void ApplyLifesteal(PawnAttribute attacker, DamageType type, float dealt)
    {
        if (attacker == null || dealt <= 0f) return;

        float ratio = type switch
        {
            DamageType.Physical => attacker.PhysicalLifesteal,
            DamageType.Magical => attacker.MagicalLifesteal,
            _ => 0f
        };
        if (ratio > 0f) HealCaster(attacker, attacker, dealt * ratio);
    }
    #endregion

    #region Single Target (first Hurtbox only)
    public static DamageResult Raycaster(PawnAttribute attacker, float damage, DamageType type,
        Vector2 from, Vector2 to, float range, LayerMask mask)
    {
        var hits = Physics2D.RaycastAll(from, (to - from).normalized, range, mask);
        return HitFirst(hits, attacker, damage, type);
    }

    // Stops at 'to'.
    public static DamageResult Raycaster(PawnAttribute attacker, float damage, DamageType type,
        Vector2 from, Vector2 to, LayerMask mask)
        => Raycaster(attacker, damage, type, from, to, Vector2.Distance(from, to), mask);

    public static DamageResult CircleCaster(PawnAttribute attacker, float damage, DamageType type,
        Vector2 from, Vector2 to, float radius, float range, LayerMask mask)
    {
        var hits = Physics2D.CircleCastAll(from, radius, (to - from).normalized, range, mask);
        return HitFirst(hits, attacker, damage, type);
    }

    public static DamageResult BoxCaster(PawnAttribute attacker, float damage, DamageType type,
        Vector2 from, Vector2 to, Vector2 size, float range, LayerMask mask)
    {
        Vector2 dir = (to - from).normalized;
        var hits = Physics2D.BoxCastAll(from, size, GFunctions.AngleOf(dir), dir, range, mask);
        return HitFirst(hits, attacker, damage, type);
    }
    #endregion

    #region AoE (every target once)
    // Piercing line
    public static List<DamageResult> RaycasterAoE(PawnAttribute attacker, float damage, DamageType type,
        Vector2 from, Vector2 to, float range, LayerMask mask)
    {
        var hits = Physics2D.RaycastAll(from, (to - from).normalized, range, mask);
        var colliders = new List<Collider2D>();
        foreach (var hit in hits) colliders.Add(hit.collider);

        return HitAll(colliders, attacker, damage, type);
    }

    public static List<DamageResult> CircleAoE(PawnAttribute attacker, float damage, DamageType type,
        Vector2 center, float radius, LayerMask mask)
        => HitAll(Physics2D.OverlapCircleAll(center, radius, mask), attacker, damage, type);

    public static List<DamageResult> BoxAoE(PawnAttribute attacker, float damage, DamageType type,
        Vector2 center, Vector2 size, float angle, LayerMask mask)
        => HitAll(Physics2D.OverlapBoxAll(center, size, angle, mask), attacker, damage, type);

    // Shotgun blast, flamethrower. angle is the full width of the cone.
    public static List<DamageResult> ConeAoE(PawnAttribute attacker, float damage, DamageType type,
        Vector2 origin, Vector2 direction, float angle, float radius, LayerMask mask)
    {
        var colliders = new List<Collider2D>();
        foreach (var col in Physics2D.OverlapCircleAll(origin, radius, mask))
            if (Vector2.Angle(direction, (Vector2)col.bounds.center - origin) <= angle * 0.5f)
                colliders.Add(col);

        return HitAll(colliders, attacker, damage, type);
    }
    #endregion

    #region Helpers
    // Looks for a Hurtbox on the collider or its parents. Skips the attacker and dead targets.
    private static bool TryGetTarget(Collider2D col, PawnAttribute attacker, out PawnAttribute target)
    {
        var hurtbox = col.GetComponentInParent<Hurtbox>();
        target = hurtbox != null ? hurtbox.GetAttribute() : null;
        return target != null && target != attacker && target.IsAlive;
    }

    private static DamageResult HitFirst(RaycastHit2D[] hits, PawnAttribute attacker, float damage, DamageType type)
    {
        foreach (var hit in hits)
            if (TryGetTarget(hit.collider, attacker, out var target))
                return Caster(attacker, target, damage, type, hit.collider.bounds.center);

        return default; // Victim == null means nothing was hit
    }

    private static List<DamageResult> HitAll(IEnumerable<Collider2D> colliders, PawnAttribute attacker,
        float damage, DamageType type)
    {
        var results = new List<DamageResult>();
        var visited = new HashSet<PawnAttribute>(); // one target may have many colliders/hurtboxes

        foreach (var col in colliders)
            if (TryGetTarget(col, attacker, out var target) && visited.Add(target))
                results.Add(Caster(attacker, target, damage, type, col.bounds.center));

        return results;
    }
    #endregion
}

public struct DamageResult
{
    public float RawDamage;
    public float FinalDamage;
    public DamageType DamageCategory;
    public bool IsCrit; // rolled in GFunctions.CalculateDamage
    public Vector3? hitpoint;

    public PawnAttribute Attacker;
    public PawnAttribute Victim;
}

public enum DamageType { Physical, Magical, True, Anomaly }

public delegate void CombatEvent(ref DamageResult result);

public interface Hurtbox
{
    PawnAttribute GetAttribute();
}