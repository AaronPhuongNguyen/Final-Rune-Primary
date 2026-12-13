using System;
using System.Threading.Tasks;
using UnityEngine;

public enum EffectWeight { Light, Medium, Heavy }

public class CameraManager : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Camera cam;
    [SerializeField] private CanvasGroup flashGroup; // full-screen image

    [Header("Follow")]
    [SerializeField] private Transform followTarget;
    [SerializeField] private Vector2 followOffset;
    [SerializeField, Min(0f)] private float followSmoothTime = 0.15f;
    [SerializeField, Min(0f)] private float lagSmoothTime = 0.6f;
    [SerializeField, Min(0.02f)] private float spikeFrameTime = 0.12f;

    [Header("Smooth Zoom")]
    [SerializeField, Range(0f, 0.5f)] private float windUpAmount = 0.15f;
    [SerializeField, Range(0.1f, 0.9f)] private float windUpTime = 0.6f;

    [Header("Testing")]
    [SerializeField] private Transform testFocusTarget;

    private static CameraManager instance;

    private Transform rig; // follow moves the rig, shake moves the camera inside it
    private Transform focusTarget;      // permanent, until StopFocus
    private Transform timedFocusTarget; // temporary, on top of the permanent one
    private Vector3 followVelocity;
    private float pauseUntil, lagUntil, spikeUntil, focusUntil, nextSpikeStep;
    private float freezeUntil, scaleBeforeFreeze = 1f, defaultLens;
    private bool isFrozen, isPunching;
    private float punchRestLens;
    private Vector2 testOffset; // fake target movement, used by the context menu
    private int swayId;

    // A new effect raises its id, which stops the older one.
    private int followId, shakeId, flashId, zoomId, freezeId;
    private bool isShaking;
    private Vector3 restPosition;

    #region Unity
    private void Awake()
    {
        instance = this;
        if (cam == null) cam = Camera.main;
        if (cam != null)
        {
            defaultLens = Lens;
            CreateRig();
        }

        if (flashGroup == null) return;
        flashGroup.alpha = 0f;
        flashGroup.interactable = false;
        flashGroup.blocksRaycasts = false; // must not block attack clicks
    }

    private void OnEnable() => RunFollow();

    private void OnDisable()
    {
        followId++;
        zoomId++;
        swayId++;
        isPunching = false;
        testOffset = Vector2.zero;
        ResetTimedEffects();
        CancelShake();
        CancelFlash();
        CancelFreeze(); // never leave the game frozen
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void CreateRig()
    {
        rig = new GameObject("CameraRig").transform;
        rig.SetParent(cam.transform.parent, false);
        rig.position = cam.transform.position;
        cam.transform.SetParent(rig, true);
    }
    #endregion

    #region Follow API
    // Follows until StopFollowing is called. snap: jump to the target without smoothing.
    public static void SetFollowTarget(Transform target, bool snap = false)
    {
        if (instance == null) return;
        instance.followTarget = target;
        instance.followVelocity = Vector3.zero;
        if (snap) SnapToTarget();
    }

    public static void SnapToTarget()
    {
        if (instance == null || instance.rig == null || instance.followTarget == null) return;
        instance.rig.position = instance.GoalFor(instance.followTarget);
        instance.followVelocity = Vector3.zero;
    }

    public static void StopFollowing() => SetFollowTarget(null);

    // Look at something else (boss, door...) until StopFocus is called.
    public static void Focus(Transform target)
    {
        if (instance == null || target == null) return;
        instance.focusTarget = target;
        instance.timedFocusTarget = null; // replaces a running timed focus
    }

    // Temporary focus. Returns to the permanent focus or the follow target after.
    public static void FocusForSeconds(Transform target, float seconds)
    {
        if (!Ready || target == null) return;
        instance.timedFocusTarget = target;
        instance.focusUntil = Time.unscaledTime + seconds;
    }

    public static void StopFocus()
    {
        if (instance == null) return;
        instance.focusTarget = instance.timedFocusTarget = null;
        instance.focusUntil = 0f;
    }

    // The camera holds still, then catches up.
    public static void PauseForSeconds(float seconds)
    {
        if (Ready) instance.pauseUntil = Extend(instance.pauseUntil, seconds);
    }

    // The camera drags far behind the target.
    public static void FakeLagForSeconds(float seconds)
    {
        if (Ready) instance.lagUntil = Extend(instance.lagUntil, seconds);
    }

    // The camera freezes and jumps in steps, like dropped frames.
    public static void FakeSpikeFrameForSeconds(float seconds)
    {
        if (Ready) instance.spikeUntil = Extend(instance.spikeUntil, seconds);
    }

    public static void StopPause()
    {
        if (instance != null) instance.pauseUntil = 0f;
    }

    public static void StopFakeLag()
    {
        if (instance != null) instance.lagUntil = 0f;
    }

    public static void StopSpikeFrame()
    {
        if (instance != null) instance.spikeUntil = instance.nextSpikeStep = 0f;
    }

    // Cancels focus, pause, lag and spike. Keeps following.
    public static void ClearFollowEffects()
    {
        StopFocus();
        StopPause();
        StopFakeLag();
        StopSpikeFrame();
    }
    #endregion

    #region Game Freeze API
    // Hit-stop: stops game time, then restores the previous time scale.
    public static void FreezeGame(float seconds)
    {
        if (!Ready || seconds <= 0f) return;
        if (!instance.isFrozen && Time.timeScale == 0f) return; // already paused by something else

        instance.freezeUntil = Extend(instance.freezeUntil, seconds);
        if (!instance.isFrozen) instance.RunFreeze();
    }

    public static void StopFreeze()
    {
        if (instance != null) instance.CancelFreeze();
    }
    #endregion

    #region Effect API
    public static void Shake(float intensity = 0.2f, float duration = 0.2f)
    {
        if (Ready && instance.cam != null) instance.RunShake(intensity, duration);
    }

    public static void Flash(float duration = 0.15f, float peakAlpha = 1f)
    {
        if (Ready && instance.flashGroup != null) instance.RunFlash(duration, peakAlpha);
    }

    // targetSize: orthographic size (2D) or field of view (3D). Bigger means zoomed out.
    // smooth: moves slightly the opposite way first, then snaps to the target.
    public static void Zoom(float targetSize, float duration = 0.3f, bool smooth = false)
    {
        if (Ready && instance.cam != null) instance.RunZoom(targetSize, duration, smooth);
    }

    public static void StopShake()
    {
        if (instance != null) instance.CancelShake();
    }

    public static void StopFlash()
    {
        if (instance != null) instance.CancelFlash();
    }

    // Keeps the current zoom level.
    public static void StopZoom()
    {
        if (instance == null) return;
        instance.zoomId++;
        instance.isPunching = false;
    }

    // Quick zoom in, then back. amount 0.1 = 10% closer.
    public static void ZoomPunch(float amount = 0.08f, float duration = 0.25f)
    {
        if (Ready && instance.cam != null) instance.RunZoomPunch(amount, duration);
    }

    // Ready-made hit feedback: freeze, shake, flash and zoom punch together.
    public static void Impact(EffectWeight weight, float multiplier = 1)
    {
        switch (weight)
        {
            case EffectWeight.Light:
                FreezeGame(0.03f * multiplier);
                Shake(0.08f * multiplier, 0.12f * multiplier);
                break;

            case EffectWeight.Medium:
                FreezeGame(0.07f * multiplier);
                Shake(0.25f * multiplier, 0.22f * multiplier);
                Flash(0.1f * multiplier, 0.3f * multiplier);
                ZoomPunch(0.05f * multiplier, 0.22f * multiplier);
                break;

            case EffectWeight.Heavy:
                FreezeGame(0.16f * multiplier);
                Shake(0.6f * multiplier, 0.45f * multiplier);
                Flash(0.25f * multiplier, 0.75f * multiplier);
                ZoomPunch(0.14f * multiplier, 0.45f * multiplier);
                break;
        }
    }

    // Returns to the zoom level the camera started with.
    public static void ResetZoom(float duration = 0.3f, bool smooth = false)
    {
        if (instance != null) Zoom(instance.defaultLens, duration, smooth);
    }

    // Stops every effect. The follow target stays.
    public static void StopAllEffects()
    {
        ClearFollowEffects();
        StopShake();
        StopFlash();
        StopZoom();
        StopFreeze();
    }

    private static bool Ready => instance != null && instance.isActiveAndEnabled;
    #endregion

    #region Context Menu Tests
    // Play mode only: right-click the component header, then choose Test.

    // Impact
    [ContextMenu("Test/Impact/1 Light")]
    private void TestImpactLight() => Test(() => Impact(EffectWeight.Light));
    [ContextMenu("Test/Impact/2 Medium")]
    private void TestImpactMedium() => Test(() => Impact(EffectWeight.Medium));
    [ContextMenu("Test/Impact/3 Heavy")]
    private void TestImpactHeavy() => Test(() => Impact(EffectWeight.Heavy));

    // Shake
    [ContextMenu("Test/Shake/1 Light")]
    private void TestShakeLight() => Test(() => Shake(0.08f, 0.15f));
    [ContextMenu("Test/Shake/2 Medium")]
    private void TestShakeMedium() => Test(() => Shake(0.25f, 0.3f));
    [ContextMenu("Test/Shake/3 Heavy")]
    private void TestShakeHeavy() => Test(() => Shake(0.7f, 0.6f));

    // Flash
    [ContextMenu("Test/Flash/1 Light")]
    private void TestFlashLight() => Test(() => Flash(0.1f, 0.25f), flashGroup);
    [ContextMenu("Test/Flash/2 Medium")]
    private void TestFlashMedium() => Test(() => Flash(0.2f, 0.55f), flashGroup);
    [ContextMenu("Test/Flash/3 Heavy")]
    private void TestFlashHeavy() => Test(() => Flash(0.5f, 1f), flashGroup);

    // Zoom Punch
    [ContextMenu("Test/Zoom Punch/1 Light")]
    private void TestPunchLight() => Test(() => ZoomPunch(0.04f, 0.2f));
    [ContextMenu("Test/Zoom Punch/2 Medium")]
    private void TestPunchMedium() => Test(() => ZoomPunch(0.1f, 0.35f));
    [ContextMenu("Test/Zoom Punch/3 Heavy")]
    private void TestPunchHeavy() => Test(() => ZoomPunch(0.22f, 0.6f));

    // Smooth Zoom Out
    [ContextMenu("Test/Smooth Zoom Out/1 Light")]
    private void TestZoomOutLight() => TestZoomOut(1.15f, 0.4f);
    [ContextMenu("Test/Smooth Zoom Out/2 Medium")]
    private void TestZoomOutMedium() => TestZoomOut(1.35f, 0.6f);
    [ContextMenu("Test/Smooth Zoom Out/3 Heavy")]
    private void TestZoomOutHeavy() => TestZoomOut(1.7f, 0.9f);

    // Freeze
    [ContextMenu("Test/Freeze/1 Light")]
    private void TestFreezeLight() => Test(() => FreezeGame(0.05f));
    [ContextMenu("Test/Freeze/2 Medium")]
    private void TestFreezeMedium() => Test(() => FreezeGame(0.2f));
    [ContextMenu("Test/Freeze/3 Heavy")]
    private void TestFreezeHeavy() => Test(() => FreezeGame(0.8f));

    // Pause
    [ContextMenu("Test/Pause/1 Light")]
    private void TestPauseLight() => TestFollow(() => PauseForSeconds(0.3f), 0.3f);
    [ContextMenu("Test/Pause/2 Medium")]
    private void TestPauseMedium() => TestFollow(() => PauseForSeconds(0.8f), 0.8f);
    [ContextMenu("Test/Pause/3 Heavy")]
    private void TestPauseHeavy() => TestFollow(() => PauseForSeconds(2f), 2f);

    // Fake Lag
    [ContextMenu("Test/Fake Lag/1 Light")]
    private void TestLagLight() => TestFollow(() => FakeLagForSeconds(0.3f), 0.3f);
    [ContextMenu("Test/Fake Lag/2 Medium")]
    private void TestLagMedium() => TestFollow(() => FakeLagForSeconds(0.8f), 0.8f);
    [ContextMenu("Test/Fake Lag/3 Heavy")]
    private void TestLagHeavy() => TestFollow(() => FakeLagForSeconds(2f), 2f);

    // Spike Frame
    [ContextMenu("Test/Spike Frame/1 Light")]
    private void TestSpikeLight() => TestFollow(() => FakeSpikeFrameForSeconds(0.3f), 0.3f);
    [ContextMenu("Test/Spike Frame/2 Medium")]
    private void TestSpikeMedium() => TestFollow(() => FakeSpikeFrameForSeconds(0.8f), 0.8f);
    [ContextMenu("Test/Spike Frame/3 Heavy")]
    private void TestSpikeHeavy() => TestFollow(() => FakeSpikeFrameForSeconds(2f), 2f);

    // Focus and cleanup
    [ContextMenu("Test/Focus/For 2 Seconds")]
    private void TestFocusTimed() => Test(() => FocusForSeconds(testFocusTarget, 2f), testFocusTarget);
    [ContextMenu("Test/Focus/Permanent")]
    private void TestFocusPermanent() => Test(() => Focus(testFocusTarget), testFocusTarget);
    [ContextMenu("Test/Focus/Stop")]
    private void TestFocusStop() => Test(StopFocus);
    [ContextMenu("Test/Reset Zoom")]
    private void TestResetZoom() => Test(() => ResetZoom());
    [ContextMenu("Test/Stop All")]
    private void TestStopAll() => StopEverything();

    // The short delay lets frames resume after the menu closes,
    // otherwise short effects can end before you see them.
    private void Test(Action effect, UnityEngine.Object required)
    {
        if (required == null)
        {
            Debug.LogWarning("CameraManager: assign the flash group or test focus target first.", this);
            return;
        }
        Test(effect);
    }

    private async void Test(Action effect)
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("CameraManager: enter Play mode to test effects.", this);
            return;
        }
        await Task.Delay(300);
        if (this != null && Application.isPlaying) effect();
    }

    private void TestZoomOut(float multiplier, float duration) => Test(async () =>
    {
        Zoom(defaultLens * multiplier, duration, smooth: true);
        int id = zoomId;
        await Task.Delay((int)((duration + 0.8f) * 1000));
        if (this != null && Application.isPlaying && id == zoomId) ResetZoom(duration);
    });

    // Sways the camera goal left and right, so follow effects show on a still target.
    private void TestFollow(Action effect, float seconds) => Test(async () =>
    {
        if (followTarget == null)
        {
            Debug.LogWarning("CameraManager: set a follow target first.", this);
            return;
        }

        int id = ++swayId;
        float total = seconds + 2f;
        bool applied = false;

        await Animate(total, () => id == swayId, t =>
        {
            float time = t * total;
            testOffset = new Vector2(Mathf.Sin(time * 4f) * 2f, 0f);

            if (applied || time < 0.8f) return;
            applied = true;
            effect();
        });

        if (this != null && id == swayId) testOffset = Vector2.zero;
    });

    private void StopEverything()
    {
        swayId++;
        testOffset = Vector2.zero;
        StopAllEffects();
    }
    #endregion

    #region Follow
    private async void RunFollow()
    {
        int id = ++followId;
        while (this != null && Application.isPlaying && isActiveAndEnabled && id == followId)
        {
            FollowStep();
            await Task.Yield();
        }
    }

    private void FollowStep()
    {
        float now = Time.unscaledTime;
        float dt = Time.unscaledDeltaTime;
        // Priority: timed focus, permanent focus, follow target.
        Transform target = now < focusUntil && timedFocusTarget != null ? timedFocusTarget
            : focusTarget != null ? focusTarget
            : followTarget;

        if (rig == null || target == null || dt <= 0f) return;

        if (now < pauseUntil)
        {
            followVelocity = Vector3.zero;
            return;
        }

        if (now < spikeUntil)
        {
            if (now < nextSpikeStep) return;
            nextSpikeStep = now + spikeFrameTime;
            rig.position = GoalFor(target);
            followVelocity = Vector3.zero;
            return;
        }

        float smoothTime = now < lagUntil ? lagSmoothTime : followSmoothTime;
        rig.position = Vector3.SmoothDamp(rig.position, GoalFor(target), ref followVelocity,
            smoothTime, Mathf.Infinity, dt);
    }

    // Keeps the rig's own depth.
    private Vector3 GoalFor(Transform target)
        => new Vector3(target.position.x + followOffset.x + testOffset.x,
            target.position.y + followOffset.y + testOffset.y, rig.position.z);

    // The follow target and permanent focus are kept.
    private void ResetTimedEffects()
    {
        pauseUntil = lagUntil = spikeUntil = focusUntil = nextSpikeStep = 0f;
        timedFocusTarget = null;
        followVelocity = Vector3.zero;
    }

    // A shorter call never cuts a longer effect that is already running.
    private static float Extend(float until, float seconds)
        => Mathf.Max(until, Time.unscaledTime + seconds);
    #endregion

    #region Effects
    private async void RunShake(float intensity, float duration)
    {
        int id = ++shakeId;
        if (!isShaking) restPosition = cam.transform.localPosition;
        isShaking = true;

        await Animate(duration, () => id == shakeId, t =>
        {
            Vector2 offset = UnityEngine.Random.insideUnitCircle * (intensity * (1f - t));
            cam.transform.localPosition = restPosition + (Vector3)offset;
        });

        if (this != null && id == shakeId) CancelShake();
    }

    private void CancelShake()
    {
        shakeId++;
        if (isShaking && cam != null) cam.transform.localPosition = restPosition;
        isShaking = false;
    }

    private async void RunFlash(float duration, float peakAlpha)
    {
        int id = ++flashId;
        flashGroup.alpha = peakAlpha;

        await Animate(duration, () => id == flashId,
            t => flashGroup.alpha = Mathf.Lerp(peakAlpha, 0f, t));
    }

    private void CancelFlash()
    {
        flashId++;
        if (flashGroup != null) flashGroup.alpha = 0f;
    }

    private async void RunFreeze()
    {
        int id = ++freezeId;
        isFrozen = true;
        scaleBeforeFreeze = Time.timeScale;
        Time.timeScale = 0f;

        while (this != null && Application.isPlaying && id == freezeId
               && Time.unscaledTime < freezeUntil)
            await Task.Yield();

        if (this != null && id == freezeId) CancelFreeze();
    }

    private void CancelFreeze()
    {
        freezeId++;
        freezeUntil = 0f;
        if (!isFrozen) return;

        isFrozen = false;
        Time.timeScale = scaleBeforeFreeze;
    }

    private async void RunZoomPunch(float amount, float duration)
    {
        int id = ++zoomId;
        Func<bool> isCurrent = () => id == zoomId;

        // Stacked punches return to the level from before the first one.
        if (!isPunching) punchRestLens = Lens;
        isPunching = true;

        float from = Lens;
        float peak = punchRestLens * (1f - amount);
        await Animate(duration * 0.25f, isCurrent,
            t => Lens = Mathf.Lerp(from, peak, 1f - (1f - t) * (1f - t)));

        if (this == null || !isCurrent()) return;

        await Animate(duration * 0.75f, isCurrent,
            t => Lens = Mathf.Lerp(peak, punchRestLens, Mathf.SmoothStep(0f, 1f, t)));

        if (this != null && isCurrent()) isPunching = false;
    }

    private async void RunZoom(float target, float duration, bool smooth)
    {
        int id = ++zoomId;
        isPunching = false;
        Func<bool> isCurrent = () => id == zoomId;
        float start = Lens;

        if (!smooth)
        {
            await Animate(duration, isCurrent,
                t => Lens = Mathf.Lerp(start, target, Mathf.SmoothStep(0f, 1f, t)));
            return;
        }

        // 1. Wind up: ease a bit away from the target.
        float windUp = Mathf.Max(0.01f, start - (target - start) * windUpAmount);
        await Animate(duration * windUpTime, isCurrent,
            t => Lens = Mathf.Lerp(start, windUp, Mathf.SmoothStep(0f, 1f, t)));

        if (this == null || !isCurrent()) return;

        // 2. Release: rush to the target and slow down at the end.
        float from = Lens;
        await Animate(duration * (1f - windUpTime), isCurrent,
            t => Lens = Mathf.Lerp(from, target, 1f - Mathf.Pow(1f - t, 3f)));
    }
    #endregion

    #region Helpers
    private float Lens
    {
        get => cam.orthographic ? cam.orthographicSize : cam.fieldOfView;
        set
        {
            if (cam.orthographic) cam.orthographicSize = value;
            else cam.fieldOfView = value;
        }
    }

    // One step per frame, t goes from 0 to 1. Unscaled time, so hit-stop doesn't freeze it.
    private async Task Animate(float duration, Func<bool> isCurrent, Action<float> apply)
    {
        if (duration <= 0f)
        {
            apply(1f);
            return;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            await Task.Yield();
            if (this == null || !Application.isPlaying || !isActiveAndEnabled || !isCurrent()) return;

            elapsed += Time.unscaledDeltaTime;
            apply(Mathf.Clamp01(elapsed / duration));
        }
    }
    #endregion
}