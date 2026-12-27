using UnityEngine;

// Reads movement from keyboard and on-screen stick, and only sends to GameInput.
public class GameControlPanel : MonoBehaviour
{
    [Tooltip("Turn off for touch controls.")]
    [SerializeField] private bool keyboardAndMouse = true;

    private Vector2 moveStick;

    #region On-screen Controls
    // Joystick: send the value while dragged, and zero on release.
    public void SetMoveStick(Vector2 value) => moveStick = value;
    #endregion

    #region Unity
    private void Update()
    {
        if (Time.timeScale <= 0f) return; // paused

        Vector2 move = moveStick;
        if (keyboardAndMouse)
        {
            Vector2 axes = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            if (axes != Vector2.zero) move = axes;
        }

        GameInput.Move(move);
    }

    private void OnDisable() => moveStick = Vector2.zero;

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) moveStick = Vector2.zero;
    }
    #endregion
}