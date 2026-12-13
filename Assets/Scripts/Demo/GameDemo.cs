using UnityEngine;

public class GameDemoTest : MonoBehaviour
{
    [SerializeField] Vector2 v;
    [SerializeField] Transform obj;
    [SerializeField] float Speed = 10;

    private void Update()
    {
        v = GameInput.GetVector2Input();

        if (obj != null) GFunctions.MoveThis(obj, v,Speed);
    }
}