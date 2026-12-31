using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public enum MoveType { Normal, Slide, Teleport }

// Counter-clockwise from the right, 45 degrees apart.
public enum Direction8 { Right, UpRight, Up, UpLeft, Left, DownLeft, Down, DownRight }

public static partial class GFunctions
{
    #region Movement
    private const float FallbackDeltaTime = 1f / 60f;

    // Objects that are sliding now, with the id of their latest slide.
    private static readonly Dictionary<Transform, int> ActiveSlides = new Dictionary<Transform, int>();
    private static int lastSlideId;

    // Normal:   one step this frame (dir * speed * dt). Ignored while sliding.
    // Slide:    interpolates over 'range' units at 'speed' units per second.
    // Teleport: jumps 'range' units instantly. 'speed' is not used.
    public static void MoveThis(Transform obj, Vector2 dir, float speed = 1f,
        MoveType type = MoveType.Normal, float range = 0f,
        bool useDelta = true, float deltaTimeFallback = FallbackDeltaTime)
    {
        if (obj == null || dir == Vector2.zero) return;

        switch (type)
        {
            case MoveType.Normal:
                if (ActiveSlides.ContainsKey(obj)) return;
                float dt = useDelta ? Time.deltaTime : deltaTimeFallback;
                obj.position += (Vector3)(dir * (speed * dt));
                break;

            case MoveType.Slide:
                if (range <= 0f || speed <= 0f) return;
                Slide(obj, Destination(obj, dir, range), speed);
                break;

            case MoveType.Teleport:
                if (range <= 0f) return;
                ActiveSlides.Remove(obj); // cancels a running slide
                obj.position = Destination(obj, dir, range);
                break;
        }
    }

    private static Vector3 Destination(Transform obj, Vector2 dir, float range)
        => obj.position + (Vector3)(dir.normalized * range);

    private static async void Slide(Transform obj, Vector3 to, float speed)
    {
        int id = ++lastSlideId; // a newer slide replaces the older one
        ActiveSlides[obj] = id;

        Vector3 from = obj.position;
        float duration = Vector3.Distance(from, to) / speed;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            await Task.Yield(); // wait for the next frame
            if (!IsCurrentSlide(obj, id)) break;

            elapsed += Time.deltaTime;
            obj.position = Vector3.Lerp(from, to, elapsed / duration);
        }

        if (ActiveSlides.TryGetValue(obj, out int current) && current == id)
            ActiveSlides.Remove(obj);
    }

    // False if the game stopped, the object is gone or disabled, or the slide was replaced.
    private static bool IsCurrentSlide(Transform obj, int id)
        => Application.isPlaying
        && obj != null
        && obj.gameObject.activeInHierarchy
        && ActiveSlides.TryGetValue(obj, out int current)
        && current == id;
    #endregion

    #region Rotation
    // Degrees, 0 = right, 90 = up.
    public static float AngleOf(Vector2 direction)
        => Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;

    public static Vector2 DirectionOf(float angle)
    {
        float radians = angle * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
    }

    public static Direction8 ToDirection8(Vector2 direction)
        => (Direction8)(Mathf.RoundToInt(AngleOf(direction) / 45f) & 7);

    public static Vector2 Snap8(Vector2 direction)
        => direction == Vector2.zero ? Vector2.zero : DirectionOf((int)ToDirection8(direction) * 45f);

    // Turns obj so its art points at worldAngle, also under mirrored (negative X) scales.
    // artAngle: where the art points unrotated (0 = right, 90 = up). Parents must be unrotated.
    public static void RotateTo(Transform obj, float worldAngle, float artAngle = 0f)
    {
        if (obj == null) return;

        if (obj.localScale.x < 0f) artAngle = 180f - artAngle;
        if (obj.parent != null && obj.parent.lossyScale.x < 0f) worldAngle = 180f - worldAngle;
        obj.localRotation = Quaternion.Euler(0f, 0f, worldAngle - artAngle);
    }

    public static void RotateThis(Transform obj, Vector2 direction, float artAngle = 0f)
    {
        if (direction != Vector2.zero) RotateTo(obj, AngleOf(direction), artAngle);
    }
    #endregion

    #region Combat Calculation
    private const float DefenseEfficiencyThreshold = 60f;

    // armour -> attacker bonuses -> victim reductions -> crit. Attacker can be null.
    public static void CalculateDamage(ref DamageResult info, DamageType type,
        PawnAttribute attacker, PawnAttribute victim)
    {
        float armour = FinalDefense(type, attacker, victim);
        float damage = Mathf.Max(0f, info.RawDamage)
            * DefenseEfficiencyThreshold / (DefenseEfficiencyThreshold + armour);

        if (attacker != null)
        {
            float typeBonus = type switch
            {
                DamageType.Physical => attacker.PhysicalDamageBonus,
                DamageType.Magical => attacker.MagicalDamageBonus,
                _ => 0f
            };
            damage *= Mathf.Max(0f, 1f + typeBonus) * Mathf.Max(0f, 1f + attacker.DamageBonus);
        }

        float resistance = type switch
        {
            DamageType.Physical => victim.PhysicalResistance,
            DamageType.Magical => victim.MagicalResistance,
            _ => 0f
        };
        damage *= Mathf.Max(0f, 1f - resistance) * Mathf.Max(0f, 1f - victim.DamageReduction);

        info.IsCrit = attacker != null && RNG.GetPercent() < attacker.CritRate;
        if (info.IsCrit) damage *= attacker.CritDamage;

        info.FinalDamage = damage;
    }

    // Real Armour = Armour * (1 - Pen%) - Pen Flat, never below 0.
    private static float FinalDefense(DamageType type, PawnAttribute attacker, PawnAttribute victim)
    {
        float armour, percent = 0f, flat = 0f;

        switch (type)
        {
            case DamageType.Physical:
                armour = victim.DEF;
                if (attacker != null) { percent = attacker.PhysicalPen_Percent; flat = attacker.PhysicalPen_Flat; }
                break;

            case DamageType.Magical:
                armour = victim.MDEF;
                if (attacker != null) { percent = attacker.MagicalPen_Percent; flat = attacker.MagicalPen_Flat; }
                break;

            default: return 0f; // True and Anomaly ignore armour
        }

        return Mathf.Max(0f, armour * (1f - Mathf.Clamp01(percent)) - flat);
    }
    #endregion
}