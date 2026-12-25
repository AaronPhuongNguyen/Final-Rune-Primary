using System;
using UnityEngine;

// Looks only. Damage is handled by PawnWeapon.
public class BulletVisual : MonoBehaviour, ITick
{
    [Tooltip("Where the art points unrotated: 0 = right, 90 = up.")]
    [SerializeField] private float artAngle;

    private Vector3 from, to;
    private float duration, elapsed;
    private Action<BulletVisual> finished;
    private TrailRenderer trail;

    private void Awake() => trail = GetComponentInChildren<TrailRenderer>();
    private void OnEnable() => TickManager.AddTick(this);
    private void OnDisable() => TickManager.RemoveTick(this);

    public void Launch(Vector2 start, Vector2 end, float time, Action<BulletVisual> onFinished)
    {
        from = start;
        to = end;
        duration = Mathf.Max(0.02f, time);
        elapsed = 0f;
        finished = onFinished;

        transform.position = from;
        GFunctions.RotateThis(transform, end - start, artAngle);
        gameObject.SetActive(true);
        if (trail != null) trail.Clear(); // no streak from the last use
    }

    public void Tick(float dt)
    {
        elapsed += dt;
        transform.position = Vector3.Lerp(from, to, elapsed / duration);
        if (elapsed >= duration) finished?.Invoke(this);
    }
}