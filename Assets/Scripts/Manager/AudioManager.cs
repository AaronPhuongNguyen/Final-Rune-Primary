using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

public enum AudioChannel { Master, Music, Sfx, Voice }

[DefaultExecutionOrder(-100)] // ready before emitters enable
public class AudioManager : MonoBehaviour
{
    #region Inspector
    [Header("Mixer (optional)")]
    [Tooltip("Expose these parameters: MasterVolume, MusicVolume, SfxVolume, VoiceVolume.")]
    [SerializeField] private AudioMixer mixer;
    [SerializeField] private AudioMixerGroup musicGroup, sfxGroup, voiceGroup;

    [Header("Music")]
    [SerializeField] private List<AudioClip> defaultMusic = new List<AudioClip>();
    [SerializeField, Min(0.01f)] private float crossfadeTime = 1.5f;

    [Header("SFX")]
    [SerializeField, Range(1, 32)] private int sfxVoices = 16;
    [Tooltip("Copies of one clip at once. The oldest restarts, so rapid fire never lags.")]
    [SerializeField, Range(1, 8)] private int voicesPerClip = 4;
    [SerializeField, Min(0)] private int sfxBuffer = 16;
    [Tooltip("A buffered sound older than this is dropped, late sounds feel wrong.")]
    [SerializeField, Min(0f)] private float sfxMaxDelay = 0.15f;

    [Header("Voice Ducking")]
    [SerializeField, Range(0f, 1f)] private float duckedMusic = 0.3f;
    [SerializeField, Range(0f, 1f)] private float duckedSfx = 0.7f;
    [SerializeField, Min(0.01f)] private float duckTime = 0.25f;
    #endregion

    #region Events
    public static event Action<AudioClip> MusicChanged, VoiceStarted, VoiceEnded;
    public static event Action<AudioChannel, float> VolumeChanged;

    // A failing subscriber must not stop the audio loop.
    private static void Raise(Action<AudioClip> handler, AudioClip clip)
    {
        try { handler?.Invoke(clip); }
        catch (Exception e) { Debug.LogException(e); }
    }
    #endregion

    #region Static State
    private class Theme
    {
        public object Owner;
        public int Priority;
        public readonly List<AudioClip> Clips = new List<AudioClip>();
    }

    private static readonly object ManualOwner = new object();
    private static readonly List<Theme> themes = new List<Theme>(); // kept even before the manager exists
    private static readonly string[] Keys = { "MasterVolume", "MusicVolume", "SfxVolume", "VoiceVolume" };
    private static readonly float[] volumes = { 1f, 1f, 1f, 1f };
    private static AudioManager instance;

    public static bool IsReady => instance != null && instance.isActiveAndEnabled;

    // Supports "Enter Play Mode" without domain reload.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        themes.Clear();
        MusicChanged = VoiceStarted = VoiceEnded = null;
        VolumeChanged = null;
    }
    #endregion

    #region Runtime
    private struct SfxRequest
    {
        public AudioClip Clip;
        public float Volume, Pitch, Delay, StartTime, Pan, Time;
        public Vector3? Position;
    }

    private readonly AudioSource[] music = new AudioSource[2];
    private readonly float[] weight = new float[2];
    private int current;
    private readonly List<AudioClip> playlist = new List<AudioClip>();
    private int track;
    private AudioClip wanted;
    private bool musicStopped;

    private AudioSource[] sfx;
    private float[] sfxBase, sfxStarted;
    private readonly List<SfxRequest> pending = new List<SfxRequest>();

    private AudioSource voice;
    private AudioClip voiceClip;
    private bool voicePlaying;
    private float voiceBase = 1f;
    private readonly Queue<(AudioClip clip, float volume)> voiceQueue = new Queue<(AudioClip, float)>();

    private readonly bool[] mixed = new bool[4]; // true: the mixer handles this channel
    private float musicDuck = 1f, sfxDuck = 1f;
    #endregion

    #region Unity
    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("Second AudioManager removed.", this);
            enabled = false;
            Destroy(this);
            return;
        }
        instance = this;

        for (int i = 0; i < Keys.Length; i++) volumes[i] = PlayerPrefs.GetFloat(Keys[i], 1f);

        for (int i = 0; i < music.Length; i++) music[i] = CreateSource("Music " + i, musicGroup, 0);
        voice = CreateSource("Voice", voiceGroup, 16);

        sfx = new AudioSource[sfxVoices];
        sfxBase = new float[sfxVoices];
        sfxStarted = new float[sfxVoices];
        for (int i = 0; i < sfxVoices; i++) sfx[i] = CreateSource("SFX " + i, sfxGroup, 128);
    }

    private void OnEnable()
    {
        if (instance != this) return;
        ApplyVolumes();
        RefreshPlaylist();
        StartCoroutine(Run());
    }

    // AudioMixer.SetFloat is ignored during Awake and OnEnable.
    private void Start() => ApplyVolumes();

    private void OnDisable()
    {
        if (instance != this) return;
        StopAllCoroutines();
        EndVoice();
        voiceQueue.Clear();
        pending.Clear();
        foreach (var source in sfx) if (source != null) source.Stop();
        for (int i = 0; i < music.Length; i++) Silence(i);
        PlayerPrefs.Save();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) PlayerPrefs.Save();
    }

    private AudioSource CreateSource(string label, AudioMixerGroup group, int priority)
    {
        var child = new GameObject(label);
        child.transform.SetParent(transform, false);
        var source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.outputAudioMixerGroup = group;
        source.priority = priority;
        return source;
    }

    // One allocation-free loop drives fades, ducking and queues.
    private IEnumerator Run()
    {
        while (true)
        {
            // Clamped, so a long frame (scene load) doesn't jump the fade.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            UpdateVoice();
            UpdateDucking(dt);
            UpdateMusic(dt);
            UpdateSfx();
            yield return null;
        }
    }
    #endregion

    #region Music API
    public static void PlayMusic(AudioClip clip) => SetPriorityMusic(ManualOwner, int.MaxValue, clip);
    public static void PlayMusic(params AudioClip[] clips) => SetPriorityMusic(ManualOwner, int.MaxValue, clips);

    // Removes what PlayMusic set.
    public static void PlayDefaultMusic() => ClearPriorityMusic(ManualOwner);

    public static void SetPriorityMusic(object owner, params AudioClip[] clips)
        => SetPriorityMusic(owner, 0, (IReadOnlyList<AudioClip>)clips);

    public static void SetPriorityMusic(object owner, int priority, params AudioClip[] clips)
        => SetPriorityMusic(owner, priority, (IReadOnlyList<AudioClip>)clips);

    // Highest priority wins. On a tie the newest wins.
    public static void SetPriorityMusic(object owner, int priority, IReadOnlyList<AudioClip> clips)
    {
        if (owner == null) return;
        themes.RemoveAll(t => t.Owner == owner);

        var theme = new Theme { Owner = owner, Priority = priority };
        if (clips != null)
            foreach (var clip in clips)
                if (clip != null) theme.Clips.Add(clip);

        if (theme.Clips.Count > 0) themes.Add(theme);
        if (instance != null) instance.RefreshPlaylist();
    }

    public static void ClearPriorityMusic(object owner)
    {
        if (themes.RemoveAll(t => t.Owner == owner) > 0 && instance != null) instance.RefreshPlaylist();
    }

    public static void SetDefaultMusic(params AudioClip[] clips)
    {
        if (instance == null) return;
        instance.defaultMusic.Clear();
        if (clips != null) instance.defaultMusic.AddRange(clips);
        instance.RefreshPlaylist();
    }

    public static void NextTrack()
    {
        if (IsReady) instance.Advance();
    }

    public static void StopMusic() => SetMusicStopped(true);
    public static void ResumeMusic() => SetMusicStopped(false);

    private static void SetMusicStopped(bool stopped)
    {
        if (instance == null) return;
        instance.musicStopped = stopped;
        instance.RefreshPlaylist();
    }
    #endregion

    #region Music Internals
    private void RefreshPlaylist()
    {
        Theme best = null;
        foreach (var theme in themes)
            if (best == null || theme.Priority >= best.Priority) best = theme;

        playlist.Clear();
        foreach (var clip in best != null ? best.Clips : defaultMusic)
            if (clip != null) playlist.Add(clip);

        // Keep the current song if the new list has it, so scene changes don't restart it.
        track = Mathf.Max(0, playlist.IndexOf(wanted));
        wanted = musicStopped || playlist.Count == 0 ? null : playlist[track];

        foreach (var source in music)
            if (source != null && source.clip == wanted) source.loop = playlist.Count == 1;
    }

    private void Advance()
    {
        if (musicStopped || playlist.Count < 2) return;
        track = (track + 1) % playlist.Count;
        wanted = playlist[track];
    }

    private void UpdateMusic(float dt)
    {
        AudioSource active = music[current];

        if (wanted != null && active.clip != wanted) TrySwitch();
        else if (wanted != null && !AudioListener.pause)
        {
            float fade = Mathf.Min(crossfadeTime, wanted.length * 0.5f);
            bool ending = !active.isPlaying || wanted.length - active.time <= fade;

            if (ending && playlist.Count > 1) Advance();
            if (!active.isPlaying && wanted == active.clip) active.Play();
        }

        float gain = Gain(AudioChannel.Music) * musicDuck;
        for (int i = 0; i < music.Length; i++)
        {
            float goal = i == current && wanted != null ? 1f : 0f;
            weight[i] = Mathf.MoveTowards(weight[i], goal, dt / crossfadeTime);
            music[i].volume = Mathf.Sin(weight[i] * Mathf.PI * 0.5f) * gain; // equal power
            if (weight[i] <= 0f && goal <= 0f && music[i].clip != null) Silence(i);
        }
    }

    private void TrySwitch()
    {
        int other = 1 - current;

        // Switching back to the song that is still fading out: just reverse the fade.
        if (music[other].clip != wanted)
        {
            if (weight[other] > 0f) return; // wait, cutting it would click
            if (wanted.loadState == AudioDataLoadState.Failed)
            {
                playlist.RemoveAll(c => c == wanted);
                track = 0;
                wanted = playlist.Count > 0 ? playlist[0] : null;
                return;
            }
            if (!IsLoaded(wanted)) return; // the old song keeps playing meanwhile

            music[other].clip = wanted;
            music[other].loop = playlist.Count == 1;
            music[other].Play();
        }

        current = other;
        Raise(MusicChanged, wanted);
    }

    private void Silence(int i)
    {
        AudioSource source = music[i];
        if (source == null) return;

        AudioClip clip = source.clip;
        source.Stop();
        source.clip = null;
        weight[i] = 0f;

        // Frees memory for clips that are loaded on demand.
        if (clip != null && !clip.preloadAudioData && clip != wanted && clip != music[1 - i].clip)
            clip.UnloadAudioData();
    }

    private static bool IsLoaded(AudioClip clip)
    {
        if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
        return clip.loadState == AudioDataLoadState.Loaded;
    }
    #endregion

    #region SFX
    // pitch and speed both drive AudioSource.pitch, so they multiply.
    // delay: seconds before playing. startTime: seconds skipped at the start of the clip.
    // pan: -1 left, 1 right (2D only).
    public static void PlaySfx(AudioClip clip, float volume = 1f, float pitch = 1f, float speed = 1f,
        float delay = 0f, float startTime = 0f, float pan = 0f)
    {
        if (IsReady) instance.RequestSfx(new SfxRequest
        {
            Clip = clip,
            Volume = volume,
            Pitch = pitch * speed,
            Delay = delay,
            StartTime = startTime,
            Pan = pan
        });
    }

    public static void PlaySfxAt(AudioClip clip, Vector3 position, float volume = 1f, float pitch = 1f,
        float speed = 1f, float delay = 0f, float startTime = 0f)
    {
        if (IsReady) instance.RequestSfx(new SfxRequest
        {
            Clip = clip,
            Volume = volume,
            Pitch = pitch * speed,
            Delay = delay,
            StartTime = startTime,
            Position = position
        });
    }

    private void RequestSfx(SfxRequest request)
    {
        if (request.Clip == null || AudioListener.pause) return;
        request.Time = Time.unscaledTime;
        request.Pitch = Mathf.Clamp(request.Pitch, 0.05f, 3f);
        request.Delay = Mathf.Max(0f, request.Delay);

        // Skip an identical immediate sound in the same frame. Delayed ones are kept.
        if (request.Delay <= 0f)
            for (int i = 0; i < sfx.Length; i++)
                if (sfx[i].clip == request.Clip && sfx[i].isPlaying && sfxStarted[i] == request.Time) return;

        if (TryPlay(request)) return;
        if (sfxBuffer == 0) return;
        if (pending.Count >= sfxBuffer) pending.RemoveAt(0);
        pending.Add(request);
    }

    private bool TryPlay(in SfxRequest request)
    {
        if (!IsLoaded(request.Clip)) return false;

        int free = -1, oldestSame = -1, same = 0;
        for (int i = 0; i < sfx.Length; i++)
        {
            if (!sfx[i].isPlaying)
            {
                if (free < 0) free = i;
            }
            else if (sfx[i].clip == request.Clip)
            {
                same++;
                if (oldestSame < 0 || sfxStarted[i] < sfxStarted[oldestSame]) oldestSame = i;
            }
        }

        // Too many copies, or no free voice: restart the oldest copy right now.
        int index = same >= voicesPerClip || free < 0 ? oldestSame : free;
        if (index >= 0)
        {
            int i = index;
            AudioSource source = sfx[i];
            source.Stop();

            source.clip = request.Clip;
            source.pitch = request.Pitch;
            source.spatialBlend = request.Position.HasValue ? 1f : 0f;
            if (request.Position.HasValue) source.transform.position = request.Position.Value;
            sfxBase[i] = Mathf.Clamp01(request.Volume);
            sfxStarted[i] = Time.unscaledTime;
            source.panStereo = Mathf.Clamp(request.Pan, -1f, 1f);
            source.time = Mathf.Clamp(request.StartTime, 0f, Mathf.Max(0f, request.Clip.length - 0.01f));
            if (request.Delay > 0f) source.PlayDelayed(request.Delay);
            else source.Play();
            return true;
        }
        return false;
    }

    private void UpdateSfx()
    {
        for (int i = 0; i < pending.Count; i++)
        {
            bool expired = Time.unscaledTime - pending[i].Time > sfxMaxDelay;
            if (expired || TryPlay(pending[i])) pending.RemoveAt(i--);
        }

        float gain = Gain(AudioChannel.Sfx) * sfxDuck;
        for (int i = 0; i < sfx.Length; i++)
            if (sfx[i].isPlaying) sfx[i].volume = sfxBase[i] * gain;
    }
    #endregion

    #region Voice
    // interrupt: replace the current line. Otherwise wait for it to finish.
    public static void PlayVoice(AudioClip clip, float volume = 1f, bool interrupt = true)
    {
        if (!IsReady || clip == null) return;
        if (interrupt) StopVoice();
        instance.voiceQueue.Enqueue((clip, Mathf.Clamp01(volume)));
    }

    public static void StopVoice()
    {
        if (instance == null) return;
        instance.voiceQueue.Clear();
        instance.EndVoice();
    }

    private void UpdateVoice()
    {
        if (voiceClip == null && voiceQueue.Count > 0) (voiceClip, voiceBase) = voiceQueue.Dequeue();

        if (voiceClip != null)
        {
            if (voicePlaying)
            {
                if (!voice.isPlaying && !AudioListener.pause) EndVoice();
            }
            else if (voiceClip.loadState == AudioDataLoadState.Failed) voiceClip = null;
            else if (IsLoaded(voiceClip))
            {
                voice.clip = voiceClip;
                voice.volume = voiceBase * Gain(AudioChannel.Voice);
                voice.Play();
                voicePlaying = true;
                Raise(VoiceStarted, voiceClip);
            }
        }

        if (voicePlaying) voice.volume = voiceBase * Gain(AudioChannel.Voice);
    }

    private void EndVoice()
    {
        AudioClip finished = voiceClip;
        bool wasPlaying = voicePlaying;
        voiceClip = null;
        voicePlaying = false;
        if (voice != null)
        {
            voice.Stop();
            voice.clip = null;
        }
        if (wasPlaying) Raise(VoiceEnded, finished);
    }

    private void UpdateDucking(float dt)
    {
        bool talking = voiceClip != null || voiceQueue.Count > 0;
        float step = dt / duckTime;
        musicDuck = Mathf.MoveTowards(musicDuck, talking ? duckedMusic : 1f, step);
        sfxDuck = Mathf.MoveTowards(sfxDuck, talking ? duckedSfx : 1f, step);
    }
    #endregion

    #region Volume
    public static float GetVolume(AudioChannel channel) => volumes[(int)channel];

    // 0 to 1, saved in PlayerPrefs. Hook your sliders here.
    public static void SetVolume(AudioChannel channel, float value)
    {
        value = Mathf.Clamp01(value);
        volumes[(int)channel] = value;
        PlayerPrefs.SetFloat(Keys[(int)channel], value);
        if (instance != null) instance.ApplyVolumes();
        VolumeChanged?.Invoke(channel, value);
    }

    private void ApplyVolumes()
    {
        for (int i = 0; i < Keys.Length; i++)
        {
            float decibels = volumes[i] > 0.0001f ? Mathf.Log10(volumes[i]) * 20f : -80f;
            mixed[i] = mixer != null && mixer.SetFloat(Keys[i], decibels);
        }
    }

    // Volume applied on the source for whatever the mixer doesn't handle.
    private float Gain(AudioChannel channel)
    {
        float master = mixed[0] ? 1f : volumes[0];
        return master * (mixed[(int)channel] ? 1f : volumes[(int)channel]);
    }
    #endregion
}