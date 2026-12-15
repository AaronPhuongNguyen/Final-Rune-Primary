using System;
using UnityEngine;

[CreateAssetMenu(menuName = "Template/Nolan", fileName = "NolanTemplate")]
public class NolanTemplate : PawnTemplate
{
    [Serializable]
    public class SwipeData          // Normal Skill
    {
        public float Radius = 1.8f;
        public float Offset = 1f;
        public EffectWeight Impact = EffectWeight.Medium;
    }

    [Serializable]
    public class ThrustData         // Burst Skill
    {
        public float Distance = 4f;
        public float Width = 1.5f;
        public EffectWeight Impact = EffectWeight.Heavy;
        public float CameraLagSeconds = 0.25f;
    }

    [Serializable]
    public class AttackFeelData     // Basic and Heavy Attack
    {
        // Passed to CameraManager.Shake in this order
        public float BasicShakeFirst = 0.04f;
        public float BasicShakeSecond = 0.08f;
        public EffectWeight HeavyImpact = EffectWeight.Light;
    }

    [Serializable]
    public class CorePassiveData
    {
        [Min(0)] public int MaxStacks = 5;
        [Tooltip("Fraction of max HP healed per stack spent.")]
        [Range(0f, 1f)] public float HealPercent = 0.03f;
        [Tooltip("Off: only Basic and Heavy hits spend stacks, so skill stacks can build up.")]
        public bool SkillHitsSpendStacks = true;
    }

    [Header("Kit")]
    public AttackFeelData AttackFeel = new();
    public SwipeData Swipe = new();
    public ThrustData Thrust = new();

    [Header("Passive")]
    public CorePassiveData CorePassive = new();
}