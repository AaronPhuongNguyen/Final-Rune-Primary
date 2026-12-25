using System;
using UnityEngine;
using UnityEngine.Events;
using Random = UnityEngine.Random; // not the gameplay RNG, sound must not shift its rolls

// Drop on any object. Call its methods from code, UnityEvents, buttons or animation events.
public class AudioEmitter : MonoBehaviour
{
    #region Inspector
    [Header("SFX (one is picked at random)")]
    [SerializeField] private AudioClip[] sfxClips;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;
    [SerializeField] private Vector2 pitchRange = new Vector2(1f, 1f);
    [SerializeField] private bool spatial;
    [SerializeField] private bool playSfxOnEnable;

    [Header("Voice")]
    [SerializeField] private AudioClip voiceClip;
    [SerializeField] private bool interruptVoice = true;
    [SerializeField] private bool playVoiceOnEnable;

    [Header("Music Theme (active while this object is enabled)")]
    [SerializeField] private AudioClip[] themeMusic;
    [Tooltip("Highest wins, e.g. scene 0, boss 10.")]
    [SerializeField] private int themePriority;

    [Header("Events")]
    [SerializeField] private UnityEvent onSfxPlayed = new UnityEvent();
    [SerializeField] private UnityEvent onVoiceStarted = new UnityEvent();
    [SerializeField] private UnityEvent onVoiceEnded = new UnityEvent();
    #endregion

    public event Action<AudioClip> SfxPlayed, VoiceStarted, VoiceEnded;

    private AudioClip requestedVoice;

    #region Unity
    protected virtual void OnEnable()
    {
        AudioManager.VoiceStarted += HandleVoiceStarted;
        AudioManager.VoiceEnded += HandleVoiceEnded;
        ApplyTheme();
        if (playSfxOnEnable) PlaySfx();
        if (playVoiceOnEnable) PlayVoice();
    }

    protected virtual void OnDisable()
    {
        AudioManager.VoiceStarted -= HandleVoiceStarted;
        AudioManager.VoiceEnded -= HandleVoiceEnded;
        ClearTheme();
        requestedVoice = null;
    }
    #endregion

    #region API
    public void PlaySfx()
    {
        if (sfxClips == null || sfxClips.Length == 0) return;
        PlaySfx(sfxClips[Random.Range(0, sfxClips.Length)]);
    }

    public void PlaySfx(AudioClip clip)
    {
        if (!CanSend(clip)) return;

        float pitch = Random.Range(pitchRange.x, pitchRange.y);
        if (spatial) AudioManager.PlaySfxAt(clip, transform.position, sfxVolume, pitch);
        else AudioManager.PlaySfx(clip, sfxVolume, pitch);

        SfxPlayed?.Invoke(clip);
        onSfxPlayed.Invoke();
    }

    public void PlayVoice() => PlayVoice(voiceClip);

    public void PlayVoice(AudioClip clip)
    {
        if (!CanSend(clip)) return;
        AudioManager.PlayVoice(clip, 1f, interruptVoice);
        requestedVoice = clip; // after the call, which may end the previous line
    }

    public void ApplyTheme()
    {
        if (themeMusic != null && themeMusic.Length > 0)
            AudioManager.SetPriorityMusic(this, themePriority, themeMusic);
    }

    public void ClearTheme() => AudioManager.ClearPriorityMusic(this);

    // Gives this emitter a new list. It is kept, so re-enabling the object restores it.
    public void SetTheme(params AudioClip[] clips) => SetTheme(themePriority, clips);

    public void SetTheme(int priority, params AudioClip[] clips)
    {
        themePriority = priority;
        themeMusic = clips != null ? (AudioClip[])clips.Clone() : null;

        if (!isActiveAndEnabled) return; // applied on enable
        ClearTheme();
        ApplyTheme();
    }
    #endregion

    private static bool CanSend(AudioClip clip)
        => clip != null && AudioManager.IsReady && clip.loadState != AudioDataLoadState.Failed;

    private void HandleVoiceStarted(AudioClip clip)
    {
        if (clip != requestedVoice) return;
        VoiceStarted?.Invoke(clip);
        onVoiceStarted.Invoke();
    }

    private void HandleVoiceEnded(AudioClip clip)
    {
        if (clip != requestedVoice) return;
        requestedVoice = null;
        VoiceEnded?.Invoke(clip);
        onVoiceEnded.Invoke();
    }
}