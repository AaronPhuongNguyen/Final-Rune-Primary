using UnityEngine;

[DefaultExecutionOrder(50)]
public class PlayerHandler : MonoBehaviour,ITick
{
    [Header("Runtime")]
    public Pawn Controlling;

    #region Cache
    private Vector2 Input;
    #endregion

    #region Tick
    private void OnEnable()
    {
        TickManager.AddTick(this);
    }
    private void OnDisable()
    {
        TickManager.RemoveTick(this);
    }
    public void Tick(float dt)
    {
        HandleInput();
    }
    #endregion

    #region Control & Input
    private void HandleInput()
    {
        Input = GameInput.GetVector2Input();
        if (Input != Vector2.zero) CommandGo();
    }
    private void CommandGo()
    {
        if(Controlling==null) return;
        Controlling.MoveCommanded?.Invoke(Input);
    }
    #endregion
}