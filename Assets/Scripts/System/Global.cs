using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public enum MoveType { Normal, Slide, Teleport }

public static class GFunctions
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

    #region Combat Calculation
    private const float DefenseEfficiencyThreshold = 60f;

    public static void CalculateDamage(ref DamageResult info, DamageType type,
        PawnAttribute attacker, PawnAttribute victim)
    {
        float defense = Mathf.Max(0f, FinalDefense(type, attacker, victim));
        float multiplier = DefenseEfficiencyThreshold / (DefenseEfficiencyThreshold + defense);
        info.FinalDamage = Mathf.Max(0f, info.RawDamage) * multiplier;
    }

    // In the future, attacker is used for Armour Penetration.
    private static float FinalDefense(DamageType type, PawnAttribute attacker, PawnAttribute victim)
        => type switch
        {
            DamageType.Physical => victim.DEF,
            DamageType.Magical => victim.MDEF,
            _ => 0f // True and Anomaly ignore defense
        };
    #endregion
}