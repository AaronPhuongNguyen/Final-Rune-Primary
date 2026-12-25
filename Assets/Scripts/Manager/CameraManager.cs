using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

public enum EffectWeight { Light, Medium, Heavy }
public enum ShakeMode { Position, Rotation, Both }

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

    [Header("Shake")]
    [SerializeField, Min(0f)] private float degreesPerIntensity = 8f; // 0.5 intensity = 4 degrees
    [SerializeField, Min(1f)] private float shakeFrequency = 30f;

    [Header("Impact Frame")]
    [SerializeField] private Color impactColorA = Color.white;
    [SerializeField] private Color impactColorB = Color.black;
    [SerializeField] private bool reduceFlashing; // accessibility: no flashes

    [Header("Smooth Zoom")]
    [SerializeField, Range(0f, 0.5f)] private float windUpAmount = 0.15f;
    [SerializeField, Range(0.1f, 0.9f)] private float windUpTime = 0.6f;

    [Header("Player Zoom (x starting zoom)")]
    [SerializeField, Range(0.3f, 1f)] private float zoomInLimit = 0.6f;
    [SerializeField, Range(1f, 3f)] private float zoomOutLimit = 1.6f;
    [SerializeField, Range(0.02f, 0.5f)] private float zoomStep = 0.1f; // per scroll notch
    [SerializeField, Min(0.01f)] private float zoomSmoothTime = 0.12f;

    [Header("Testing")]
    [SerializeField] private Transform testFocusTarget; // also used to test the anchor

    private const float MaxStep = 0.05f; // a lag spike can't skip a whole effect

    public static CameraManager instance;
    public static bool Exists => instance != null && instance.isActiveAndEnabled;

    private Transform rig; // follow moves the rig, shake moves the camera inside it
    private Vector3 restPosition;
    private Quaternion restRotation;
    private int loopId;

    // Follow
    private Transform focusTarget, timedFocusTarget, anchor;
    private Vector3 followVelocity, anchorReturn;
    private bool anchorSmooth, isAnchored;
    private float focusLeft, pauseLeft, lagLeft, spikeLeft, nextSpike;

    // Effects
    private float shakeStrength, shakeDuration, shakeLeft, shakeSeed;
    private ShakeMode shakeMode;
    private float flashDuration, flashLeft, flashPeak;
    private float impactDuration, impactLeft;
    private Graphic flashGraphic;
    private Color flashBaseColor;
    private float freezeLeft, scaleBeforeFreeze = 1f;
    private bool isFrozen;

    // Zoom: an optional first part (from -> mid), then mid -> to
    private float zoomFrom, zoomMid, zoomTo, zoomFirst, zoomSecond, zoomTime, defaultLens, punchRestLens;
    private bool isZooming, isPunching;
    private float userZoomTarget, userZoomVelocity;
    private bool isUserZooming;

    private float swayLeft, swayTime; // fake target movement for tests
    private Vector2 testOffset;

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
        flashGraphic = flashGroup.GetComponentInChildren<Graphic>();
        if (flashGraphic != null) flashBaseColor = flashGraphic.color;
    }

    private void OnEnable() => RunLoop();

    private void OnDisable()
    {
        loopId++;
        StopAll();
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
        restPosition = cam.transform.localPosition;
        restRotation = cam.transform.localRotation;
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

    // Sticks the camera to another object until ReleaseCamera. Beats follow, focus and lag.
    public static void AnchorCamera(Transform target, bool smooth = false)
    {
        if (!Exists || target == null || instance.rig == null) return;

        if (!instance.isAnchored) instance.anchorReturn = instance.rig.position;
        instance.anchor = target;
        instance.anchorSmooth = smooth;
        instance.isAnchored = true;
        instance.followVelocity = Vector3.zero;
    }

    public static void ReleaseCamera()
    {
        if (instance != null) instance.Release();
    }

    // Look at something else (boss, door...) until StopFocus is called.
    public static void Focus(Transform target)
    {
        if (instance == null || target == null) return;
        instance.focusTarget = target;
        instance.focusLeft = 0f; // replaces a running timed focus
    }

    // Temporary focus. Returns to the permanent focus or the follow target after.
    public static void FocusForSeconds(Transform target, float seconds)
    {
        if (!Exists || target == null) return;
        instance.timedFocusTarget = target;
        instance.focusLeft = seconds;
    }

    public static void StopFocus()
    {
        if (instance == null) return;
        instance.focusTarget = instance.timedFocusTarget = null;
        instance.focusLeft = 0f;
    }

    // A shorter call never cuts a longer effect that is already running.
    public static void PauseForSeconds(float seconds)
    {
        if (Exists) instance.pauseLeft = Mathf.Max(instance.pauseLeft, seconds);
    }

    public static void FakeLagForSeconds(float seconds)
    {
        if (Exists) instance.lagLeft = Mathf.Max(instance.lagLeft, seconds);
    }

    public static void FakeSpikeFrameForSeconds(float seconds)
    {
        if (Exists) instance.spikeLeft = Mathf.Max(instance.spikeLeft, seconds);
    }

    public static void StopPause() { if (instance != null) instance.pauseLeft = 0f; }
    public static void StopFakeLag() { if (instance != null) instance.lagLeft = 0f; }
    public static void StopSpikeFrame() { if (instance != null) instance.spikeLeft = instance.nextSpike = 0f; }

    // Cancels focus, pause, lag and spike. Keeps following and the anchor.
    public static void ClearFollowEffects()
    {
        StopFocus();
        StopPause();
        StopFakeLag();
        StopSpikeFrame();
    }
    #endregion

    #region Effect API
    // Hit-stop: stops game time, then restores the previous time scale.
    public static void FreezeGame(float seconds)
    {
        if (!Exists || seconds <= 0f) return;

        if (!instance.isFrozen)
        {
            if (Time.timeScale == 0f) return; // already paused by something else
            instance.scaleBeforeFreeze = Time.timeScale;
            instance.isFrozen = true;
            Time.timeScale = 0f;
        }
        instance.freezeLeft = Mathf.Max(instance.freezeLeft, seconds);
    }

    public static void StopFreeze() { if (instance != null) instance.EndFreeze(); }

    // A weaker shake never cuts off a stronger one.
    public static void Shake(float intensity = 0.2f, float duration = 0.2f, ShakeMode mode = ShakeMode.Position)
    {
        if (!Exists || instance.cam == null || duration <= 0f) return;

        float current = instance.shakeLeft > 0f
            ? instance.shakeStrength * instance.shakeLeft / instance.shakeDuration : 0f;
        if (intensity < current) return;

        instance.RestoreCamera(); // the mode may change
        instance.shakeStrength = intensity;
        instance.shakeDuration = instance.shakeLeft = duration;
        instance.shakeMode = mode;
        instance.shakeSeed = UnityEngine.Random.Range(0f, 100f);
    }

    public static void StopShake() { if (instance != null) instance.EndShake(); }

    public static void Flash(float duration = 0.15f, float peakAlpha = 1f)
    {
        if (!Exists || instance.flashGroup == null || instance.reduceFlashing || duration <= 0f) return;
        instance.flashDuration = instance.flashLeft = duration;
        instance.flashPeak = peakAlpha;
    }

    public static void StopFlash() { if (instance != null) instance.EndFlash(); }

    // Anime style hit: the game holds while the screen cuts between two solid colors.
    public static void ImpactFrame(float duration = 0.1f)
    {
        if (!Exists || duration <= 0f) return;

        FreezeGame(duration);
        ZoomPunch(0.06f, duration * 2f);
        if (instance.flashGroup == null || instance.reduceFlashing) return;
        instance.impactDuration = instance.impactLeft = duration;
    }

    // targetSize: orthographic size (2D) or field of view (3D). Bigger means zoomed out.
    // smooth: moves slightly the opposite way first, then rushes to the target.
    public static void Zoom(float targetSize, float duration = 0.3f, bool smooth = false)
    {
        if (!Exists || instance.cam == null) return;

        float start = instance.Lens;
        float windUp = smooth
            ? Mathf.Max(0.01f, start - (targetSize - start) * instance.windUpAmount) : start;
        float first = smooth ? duration * instance.windUpTime : 0f;

        instance.isPunching = false;
        instance.StartZoom(windUp, targetSize, first, duration - first);
    }

    // Quick zoom in, then back. amount 0.1 = 10% closer.
    public static void ZoomPunch(float amount = 0.08f, float duration = 0.25f)
    {
        if (!Exists || instance.cam == null) return;

        // Stacked punches return to the level from before the first one.
        if (!instance.isPunching) instance.punchRestLens = instance.RestLens;
        instance.isPunching = true;

        float peak = instance.punchRestLens * (1f - amount);
        instance.StartZoom(peak, instance.punchRestLens, duration * 0.25f, duration * 0.75f);
    }

    // Keeps the current zoom level.
    public static void StopZoom()
    {
        if (instance != null) instance.isZooming = instance.isPunching = instance.isUserZooming = false;
    }

    // Player zoom. Positive steps zoom in. Repeated calls blend without restarting.
    public static void ZoomBy(float steps)
    {
        if (!Exists || instance.cam == null) return;

        // Multiplying makes every notch feel the same, near or far.
        float target = instance.RestLens * Mathf.Pow(1f - instance.zoomStep, steps);
        instance.userZoomTarget = Mathf.Clamp(target,
            instance.defaultLens * instance.zoomInLimit, instance.defaultLens * instance.zoomOutLimit);

        if (!instance.isUserZooming) instance.userZoomVelocity = 0f;
        instance.isZooming = instance.isPunching = false;
        instance.isUserZooming = true;
    }

    // Returns to the zoom level the camera started with.
    public static void ResetZoom(float duration = 0.3f, bool smooth = false)
    {
        if (instance != null) Zoom(instance.defaultLens, duration, smooth);
    }

    // Ready-made hit feedback.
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
                Shake(0.6f * multiplier, 0.45f * multiplier, ShakeMode.Both);
                Flash(0.25f * multiplier, 0.75f * multiplier);
                ZoomPunch(0.14f * multiplier, 0.45f * multiplier);
                break;
        }
    }

    // Stops every effect. The follow target and the anchor stay.
    public static void StopAllEffects()
    {
        ClearFollowEffects();
        StopShake();
        StopFlash();
        StopZoom();
        StopFreeze();
    }
    #endregion

    #region Loop
    // One loop drives everything, using unscaled time so it runs during hit-stop.
    private async void RunLoop()
    {
        int id = ++loopId;
        while (this != null && Application.isPlaying && isActiveAndEnabled && id == loopId)
        {
            try
            {
                Step(Mathf.Min(Time.unscaledDeltaTime, MaxStep));
            }
            catch (Exception e)
            {
                Debug.LogException(e, this); // the camera keeps running
            }
            await Task.Yield();
        }
    }

    private void Step(float dt)
    {
        if (dt <= 0f) return;

        StepSway(dt);
        StepFollow(dt);
        StepShake(dt);
        StepOverlay(dt);
        StepZoom(dt);

        if (isFrozen && (freezeLeft -= dt) <= 0f) EndFreeze();
    }

    private void StepFollow(float dt)
    {
        if (rig == null) return;

        if (isAnchored)
        {
            if (anchor == null) { Release(); return; } // the anchor was destroyed
            Vector3 goal = new Vector3(anchor.position.x, anchor.position.y, rig.position.z);
            rig.position = anchorSmooth ? Damp(goal, followSmoothTime, dt) : goal;
            return;
        }

        if (focusLeft > 0f) focusLeft -= dt;
        if (lagLeft > 0f) lagLeft -= dt;
        if (spikeLeft > 0f) spikeLeft -= dt;

        // Priority: timed focus, permanent focus, follow target.
        Transform target = focusLeft > 0f && timedFocusTarget != null ? timedFocusTarget
            : focusTarget != null ? focusTarget
            : followTarget;

        if (pauseLeft > 0f)
        {
            pauseLeft -= dt;
            followVelocity = Vector3.zero;
            return;
        }
        if (target == null) return;

        if (spikeLeft > 0f)
        {
            if ((nextSpike -= dt) > 0f) return;
            nextSpike = spikeFrameTime;
            rig.position = GoalFor(target);
            followVelocity = Vector3.zero;
            return;
        }

        rig.position = Damp(GoalFor(target), lagLeft > 0f ? lagSmoothTime : followSmoothTime, dt);
    }

    private void StepShake(float dt)
    {
        if (shakeLeft <= 0f) return;
        if ((shakeLeft -= dt) <= 0f) { EndShake(); return; }

        float strength = shakeStrength * (shakeLeft / shakeDuration);
        float t = shakeSeed + (shakeDuration - shakeLeft) * shakeFrequency;

        if (shakeMode != ShakeMode.Rotation)
            cam.transform.localPosition = restPosition + new Vector3(Noise(t, 0f), Noise(t, 10f), 0f) * strength;

        if (shakeMode != ShakeMode.Position)
            cam.transform.localRotation = restRotation
                * Quaternion.Euler(0f, 0f, Noise(t, 20f) * strength * degreesPerIntensity);
    }

    private void StepOverlay(float dt)
    {
        if (flashGroup == null) return;
        if (flashLeft > 0f) flashLeft -= dt;

        if (impactLeft > 0f)
        {
            if ((impactLeft -= dt) > 0f)
            {
                flashGroup.alpha = 1f;
                if (flashGraphic != null)
                    flashGraphic.color = impactLeft > impactDuration * 0.5f ? impactColorA : impactColorB;
                return;
            }
            RestoreFlashColor();
            flashGroup.alpha = 0f;
        }

        if (flashDuration <= 0f) return;
        flashGroup.alpha = flashPeak * Mathf.Clamp01(flashLeft / flashDuration);
        if (flashLeft <= 0f) flashDuration = 0f;
    }

    private void StepZoom(float dt)
    {
        if (isUserZooming)
        {
            Lens = Mathf.SmoothDamp(Lens, userZoomTarget, ref userZoomVelocity,
                zoomSmoothTime, Mathf.Infinity, dt);
            if (Mathf.Abs(Lens - userZoomTarget) < 0.001f)
            {
                Lens = userZoomTarget;
                isUserZooming = false;
            }
            return;
        }

        if (!isZooming) return;
        zoomTime += dt;

        if (zoomTime < zoomFirst)
        {
            Lens = Mathf.Lerp(zoomFrom, zoomMid, Mathf.SmoothStep(0f, 1f, zoomTime / zoomFirst));
            return;
        }

        float t = zoomSecond > 0f ? Mathf.Clamp01((zoomTime - zoomFirst) / zoomSecond) : 1f;
        Lens = Mathf.Lerp(zoomMid, zoomTo, Mathf.SmoothStep(0f, 1f, t));
        if (t >= 1f) isZooming = isPunching = false;
    }

    // Sways the camera goal, so follow effects show on a still target.
    private void StepSway(float dt)
    {
        if (swayLeft <= 0f) return;
        swayLeft -= dt;
        swayTime += dt;
        testOffset = swayLeft > 0f ? new Vector2(Mathf.Sin(swayTime * 4f) * 2f, 0f) : Vector2.zero;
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

    // The level the camera will settle on after the current zoom or punch.
    private float RestLens => isUserZooming ? userZoomTarget
        : isPunching ? punchRestLens
        : isZooming ? zoomTo
        : Lens;

    private void StartZoom(float mid, float to, float first, float second)
    {
        isUserZooming = false;
        zoomFrom = Lens;
        zoomMid = mid;
        zoomTo = to;
        zoomFirst = first;
        zoomSecond = second;
        zoomTime = 0f;
        isZooming = true;
    }

    // -1 to 1, smooth and random looking.
    private static float Noise(float x, float y) => Mathf.PerlinNoise(x, y) * 2f - 1f;

    private Vector3 Damp(Vector3 goal, float smoothTime, float dt)
        => Vector3.SmoothDamp(rig.position, goal, ref followVelocity, smoothTime, Mathf.Infinity, dt);

    // Keeps the rig's own depth.
    private Vector3 GoalFor(Transform target)
        => new Vector3(target.position.x + followOffset.x + testOffset.x,
            target.position.y + followOffset.y + testOffset.y, rig.position.z);

    private void Release()
    {
        if (!isAnchored) return;
        isAnchored = false;
        anchor = null;
        followVelocity = Vector3.zero;

        // With nothing to follow, go back to where the camera was.
        if (followTarget == null && focusTarget == null && rig != null) rig.position = anchorReturn;
    }

    private void RestoreCamera()
    {
        if (cam == null || rig == null) return;
        cam.transform.localPosition = restPosition;
        cam.transform.localRotation = restRotation;
    }

    private void EndShake()
    {
        shakeLeft = 0f;
        RestoreCamera();
    }

    private void RestoreFlashColor()
    {
        if (flashGraphic != null) flashGraphic.color = flashBaseColor;
    }

    private void EndFlash()
    {
        flashLeft = flashDuration = impactLeft = 0f;
        RestoreFlashColor();
        if (flashGroup != null) flashGroup.alpha = 0f;
    }

    private void EndFreeze()
    {
        freezeLeft = 0f;
        if (!isFrozen) return;

        isFrozen = false;
        Time.timeScale = scaleBeforeFreeze;
    }

    private void StopAll()
    {
        swayLeft = 0f;
        testOffset = Vector2.zero;
        pauseLeft = lagLeft = spikeLeft = focusLeft = nextSpike = 0f;
        isZooming = isPunching = isUserZooming = false;
        Release();
        EndShake();
        EndFlash();
        EndFreeze(); // never leave the game frozen
    }
    #endregion

    #region Context Menu Tests
    // Play mode only: right-click the component header, then choose Test.
    [ContextMenu("Test/Impact/1 Light")] private void T1() => Impact(EffectWeight.Light);
    [ContextMenu("Test/Impact/2 Medium")] private void T2() => Impact(EffectWeight.Medium);
    [ContextMenu("Test/Impact/3 Heavy")] private void T3() => Impact(EffectWeight.Heavy);
    [ContextMenu("Test/Impact Frame/1 Light")] private void T4() => ImpactFrame(0.06f);
    [ContextMenu("Test/Impact Frame/2 Medium")] private void T5() => ImpactFrame(0.12f);
    [ContextMenu("Test/Impact Frame/3 Heavy")] private void T6() => ImpactFrame(0.22f);

    [ContextMenu("Test/Shake Position/1 Light")] private void T7() => Shake(0.08f, 0.15f);
    [ContextMenu("Test/Shake Position/2 Medium")] private void T8() => Shake(0.25f, 0.3f);
    [ContextMenu("Test/Shake Position/3 Heavy")] private void T9() => Shake(0.7f, 0.6f);
    [ContextMenu("Test/Shake Rotation/1 Light")] private void T10() => Shake(0.1f, 0.15f, ShakeMode.Rotation);
    [ContextMenu("Test/Shake Rotation/2 Medium")] private void T11() => Shake(0.3f, 0.3f, ShakeMode.Rotation);
    [ContextMenu("Test/Shake Rotation/3 Heavy")] private void T12() => Shake(0.8f, 0.6f, ShakeMode.Rotation);
    [ContextMenu("Test/Shake Both/1 Light")] private void T13() => Shake(0.1f, 0.15f, ShakeMode.Both);
    [ContextMenu("Test/Shake Both/2 Medium")] private void T14() => Shake(0.3f, 0.3f, ShakeMode.Both);
    [ContextMenu("Test/Shake Both/3 Heavy")] private void T15() => Shake(0.8f, 0.6f, ShakeMode.Both);

    [ContextMenu("Test/Flash/1 Light")] private void T16() => Flash(0.1f, 0.25f);
    [ContextMenu("Test/Flash/2 Medium")] private void T17() => Flash(0.2f, 0.55f);
    [ContextMenu("Test/Flash/3 Heavy")] private void T18() => Flash(0.5f, 1f);
    [ContextMenu("Test/Zoom Punch/1 Light")] private void T19() => ZoomPunch(0.04f, 0.2f);
    [ContextMenu("Test/Zoom Punch/2 Medium")] private void T20() => ZoomPunch(0.1f, 0.35f);
    [ContextMenu("Test/Zoom Punch/3 Heavy")] private void T21() => ZoomPunch(0.22f, 0.6f);
    [ContextMenu("Test/Smooth Zoom Out")] private void T22() => Zoom(defaultLens * 1.35f, 0.6f, true);
    [ContextMenu("Test/Reset Zoom")] private void T23() => ResetZoom();

    [ContextMenu("Test/Freeze/1 Light")] private void T24() => FreezeGame(0.05f);
    [ContextMenu("Test/Freeze/2 Medium")] private void T25() => FreezeGame(0.2f);
    [ContextMenu("Test/Freeze/3 Heavy")] private void T26() => FreezeGame(0.8f);

    [ContextMenu("Test/Pause")] private void T27() { Sway(); PauseForSeconds(1f); }
    [ContextMenu("Test/Fake Lag")] private void T28() { Sway(); FakeLagForSeconds(2f); }
    [ContextMenu("Test/Spike Frame")] private void T29() { Sway(); FakeSpikeFrameForSeconds(2f); }

    [ContextMenu("Test/Anchor")] private void T30() => AnchorCamera(testFocusTarget, true);
    [ContextMenu("Test/Release")] private void T31() => ReleaseCamera();
    [ContextMenu("Test/Focus 2 Seconds")] private void T32() => FocusForSeconds(testFocusTarget, 2f);
    [ContextMenu("Test/Stop All")] private void T33() { swayLeft = 0f; testOffset = Vector2.zero; ReleaseCamera(); StopAllEffects(); }

    private void Sway()
    {
        swayLeft = 3f;
        swayTime = 0f;
    }
    #endregion
}