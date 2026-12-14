using UnityEngine;
using System.Collections.Generic;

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
            Victim = victim
        };

        GFunctions.CalculateDamage(ref result, type, attacker, victim);

        // Listeners may change FinalDamage (crit, shield, etc.)
        attacker?.OnDealDamage?.Invoke(ref result);
        victim.OnTakeDamage?.Invoke(ref result);

        victim.DecreaseHP(result.FinalDamage);
        if (hitPoint.HasValue) DamagePopUpManager.Show(result, hitPoint.Value);
        return result;
    }
    #endregion

    #region Single Target (first Hurtbox only)
    public static DamageResult Raycaster(PawnAttribute attacker, float damage, DamageType type,
        Vector2 from, Vector2 to, float range, LayerMask mask)
    {
        var hits = Physics2D.RaycastAll(from, (to - from).normalized, range, mask);
        return HitFirst(hits, attacker, damage, type);
    }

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
        var hits = Physics2D.BoxCastAll(from, size, Angle(dir), dir, range, mask);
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
    #endregion

    #region Helpers
    private static float Angle(Vector2 dir) => Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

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
    public bool IsCrit; // set by an OnDealDamage listener

    public PawnAttribute Attacker;
    public PawnAttribute Victim;
}
public enum DamageType
{
    Physical,
    Magical,
    True,
    Anomaly
}
public delegate void CombatEvent(ref DamageResult result);
public interface Hurtbox
{
    public PawnAttribute GetAttribute();
}