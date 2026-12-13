using System;
using UnityEngine;

public class Pawn : MonoBehaviour,ITick
{
    [Header("Neccessary")]
    public PawnAttribute Attribute;

    #region Unity
    private void OnEnable()
    {
        TickManager.AddTick(this);
    }
    private void OnDisable()
    {
        TickManager.RemoveTick(this);
    }
    #endregion

    #region Tick
    public virtual void Tick(float dt) { }
    #endregion

    #region Combat Events
    //These will trigger the pawn's skills in child
    //The controller just need to trigger the event, the child class will handle the skill
    public Action BasicAttackDeployed, HeavyAttackDeployed;
    public Action NormalSkillDeployed, BurstSkillDeployed;
    #endregion
}