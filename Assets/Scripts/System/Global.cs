using System;
using UnityEngine;

public static class GFunctions
{
    #region Movement

    public static void MoveThis(Transform obj, Vector2 dir, float speed, bool useDelta=true,float deltaTimeFallback=0.0167f)
    {
        float dt = 0;
        if (useDelta) dt = Time.deltaTime;
        else dt = deltaTimeFallback;

        Vector3 step = dir * speed * dt;
        obj.position += step;
    }
    public static void MoveThis(Transform obj, Vector2 dir) => MoveThis(obj, dir, 1);
    #endregion

    #region Combat Calculation
    private const int DefenseEfficiencyThreshold = 60;
    public static void CalculateDamage(ref DamageResult info, DamageType type,PawnAttribute attacker,PawnAttribute victim)
    {
        float def = DefenseEfficiencyThreshold / (DefenseEfficiencyThreshold + FinalDefense(type, attacker,victim));
        float dmg = info.RawDamage * def;
        info.FinalDamage = dmg;
    }
    private static float FinalDefense(DamageType type,PawnAttribute attacker, PawnAttribute victim)
    {
        float victimDefense = type switch
        {
            DamageType.Physical => victim.DEF,
            DamageType.Magical => victim.MDEF,
            DamageType.True => 0,
            DamageType.Anomaly => 0,
            _ => 0,
        };
        //in the future, we'll add Armour Penetration
        return victimDefense;
    }
    #endregion
}
