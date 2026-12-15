using System;
using UnityEngine;

// Only what is unique to Nolan. Everything shared is in PawnTemplate.
[CreateAssetMenu(menuName = "Template/Nolan", fileName = "NolanTemplate")]
public class NolanTemplate : PawnTemplate
{
    [Serializable]
    public class SwipeData          // Normal Skill
    {
        public float Radius = 1.8f;
        public float Offset = 1f;
    }

    [Serializable]
    public class ThrustData         // Burst Skill
    {
        public float Distance = 4f;
        public float Width = 1.5f;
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

    [Header("Nolan's Shapes")]
    public SwipeData Swipe = new();
    public ThrustData Thrust = new();

    [Header("Nolan's Passive")]
    public CorePassiveData CorePassive = new();
}