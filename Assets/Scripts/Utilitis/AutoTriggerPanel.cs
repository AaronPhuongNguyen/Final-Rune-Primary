using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// A class that helps editor interact with method in Inspector without changing the inside code.
/// This class calls method via UnityEvent, drag logic in there to trigger default events such as: Awake,Start,OnEnable,OnDisable,...etc
/// </summary>
public sealed class AutoTriggerPanel : MonoBehaviour
{
    [Header("Event Trigger")]
    [Tooltip("Use EventTrigger? These events below will be triggered at desired condition")]
    [SerializeField] private bool UseTrigger = true;

    [Header("Lifecycle")]
    [SerializeField] private UnityEvent TriggeredByAwake;
    [SerializeField] private UnityEvent TriggeredByOnEnable;
    [SerializeField] private UnityEvent TriggeredByStart;
    [SerializeField] private UnityEvent TriggeredByOnDisable;
    [SerializeField] private UnityEvent TriggeredByOnDestroy;

    [Header("Update Loop (called very often)")]
    [SerializeField] private UnityEvent TriggeredByFixedUpdate;
    [SerializeField] private UnityEvent TriggeredByUpdate;
    [SerializeField] private UnityEvent TriggeredByLateUpdate;

    [Header("Application")]
    [SerializeField] private UnityEvent<bool> TriggeredByOnApplicationFocus;
    [SerializeField] private UnityEvent<bool> TriggeredByOnApplicationPause;
    [SerializeField] private UnityEvent TriggeredByOnApplicationQuit;

    #region API
    private void Awake() => Fire(TriggeredByAwake);
    private void OnEnable() => Fire(TriggeredByOnEnable);
    private void Start() => Fire(TriggeredByStart);
    private void OnDisable() => Fire(TriggeredByOnDisable);
    private void OnDestroy() => Fire(TriggeredByOnDestroy);

    private void FixedUpdate() => Fire(TriggeredByFixedUpdate);
    private void Update() => Fire(TriggeredByUpdate);
    private void LateUpdate() => Fire(TriggeredByLateUpdate);

    private void OnApplicationFocus(bool hasFocus) => Fire(TriggeredByOnApplicationFocus, hasFocus);
    private void OnApplicationPause(bool isPaused) => Fire(TriggeredByOnApplicationPause, isPaused);
    private void OnApplicationQuit() => Fire(TriggeredByOnApplicationQuit);    
    #endregion

    #region Helpers
    private void Fire(UnityEvent unityEvent)
    {
        if (UseTrigger) unityEvent?.Invoke();
    }

    private void Fire<T>(UnityEvent<T> unityEvent, T value)
    {
        if (UseTrigger) unityEvent?.Invoke(value);
    }
    #endregion
}