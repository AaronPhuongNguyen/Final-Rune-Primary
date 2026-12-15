using UnityEngine;
using UnityEngine.Events;

public enum CameraAction { Impact, ImpactFrame, Shake, Flash, ZoomPunch, Focus, Anchor, Release, Follow }

// Drop on any object to use the camera. Every call is safe when there is no CameraManager.
public class CameraTrigger : MonoBehaviour
{
    [Header("What Play() does")]
    [SerializeField] private CameraAction action = CameraAction.Impact;
    [SerializeField] private EffectWeight weight = EffectWeight.Medium;
    [SerializeField] private ShakeMode shakeMode = ShakeMode.Both;
    [SerializeField, Min(0f)] private float intensity = 0.3f; // shake, flash alpha, zoom amount
    [SerializeField, Min(0f)] private float duration = 0.25f; // 0 = Focus and Anchor stay
    [SerializeField] private Transform target;                // empty = this object

    [Header("Automatic")]
    [SerializeField] private bool playOnEnable;
    [SerializeField] private bool playOnTriggerEnter;
    [SerializeField] private LayerMask triggerLayers = ~0;
    [SerializeField] private bool releaseOnTriggerExit;

    [Header("Events")]
    public UnityEvent OnPlayed;
    public UnityEvent OnFinished;       // after 'duration'
    public UnityEvent OnReleased;
    public UnityEvent OnCameraMissing;

    private Transform Target => target != null ? target : transform;

    // Start, not the first OnEnable, so the manager has already run its Awake.
    private bool started;

    private void Start()
    {
        started = true;
        if (playOnEnable) Play();
    }

    private void OnEnable()
    {
        if (started && playOnEnable) Play();
    }

    private void OnDisable() => CancelInvoke();

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (playOnTriggerEnter && Matches(other)) Play();
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (releaseOnTriggerExit && Matches(other)) Release();
    }

    private bool Matches(Collider2D other) => (triggerLayers.value & (1 << other.gameObject.layer)) != 0;

    #region Calls (usable from any UnityEvent or script)
    public void Play() => Run(action);
    public void Impact() => Run(CameraAction.Impact);
    public void ImpactFrame() => Run(CameraAction.ImpactFrame);
    public void Shake() => Run(CameraAction.Shake);
    public void Flash() => Run(CameraAction.Flash);
    public void ZoomPunch() => Run(CameraAction.ZoomPunch);
    public void Focus() => Run(CameraAction.Focus);
    public void Anchor() => Run(CameraAction.Anchor);
    public void Release() => Run(CameraAction.Release);
    public void Follow() => Run(CameraAction.Follow);
    #endregion

    private void Run(CameraAction what)
    {
        if (!CameraManager.Exists)
        {
            OnCameraMissing?.Invoke();
            return;
        }

        switch (what)
        {
            case CameraAction.Impact: CameraManager.Impact(weight); break;
            case CameraAction.ImpactFrame: CameraManager.ImpactFrame(duration); break;
            case CameraAction.Shake: CameraManager.Shake(intensity, duration, shakeMode); break;
            case CameraAction.Flash: CameraManager.Flash(duration, intensity); break;
            case CameraAction.ZoomPunch: CameraManager.ZoomPunch(intensity, duration); break;
            case CameraAction.Follow: CameraManager.SetFollowTarget(Target); break;
            case CameraAction.Anchor: CameraManager.AnchorCamera(Target, smooth: true); break;
            case CameraAction.Focus:
                if (duration > 0f) CameraManager.FocusForSeconds(Target, duration);
                else CameraManager.Focus(Target);
                break;
            case CameraAction.Release:
                CancelInvoke();
                CameraManager.ReleaseCamera();
                CameraManager.StopFocus();
                OnReleased?.Invoke();
                return;
        }

        OnPlayed?.Invoke();
        if (duration <= 0f) return;

        CancelInvoke();
        // A timed anchor releases itself. Invoke uses game time.
        Invoke(what == CameraAction.Anchor ? nameof(FinishAnchor) : nameof(Finish), duration);
    }

    private void Finish() => OnFinished?.Invoke();

    private void FinishAnchor()
    {
        CameraManager.ReleaseCamera();
        OnReleased?.Invoke();
        Finish();
    }

    [ContextMenu("Test/Play")]
    private void TestPlay() { if (Application.isPlaying) Play(); }
}