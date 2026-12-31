using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Persistent loading screen. Uses your canvas, or builds its own. Use it through LoadingReport.
// Progress = (scene load + current step) / (1 + total step). Without a scene load: current / total.
// Time.timeScale is 0 while loading and 1 when the screen closes.
[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)] // awake before any script that reports steps
public sealed class LoadingHandler : MonoBehaviour
{
    private const int ActivationFrames = 3;   // time for Awake/Start to register steps
    private const float BarSpeed = 1.5f;      // bar fill per second
    private const float SpinSpeed = 270f;     // degrees per second
    private const float StallTimeout = 60f;   // seconds without progress before giving up

    public static LoadingHandler Instance { get; private set; }

    public bool IsLoading { get; private set; }
    public int CurrentStep { get; private set; }
    public int TotalStep { get; private set; }
    public float Progress { get; private set; } // value shown on screen, 0..1

    [Tooltip("On: your design below is removed and a simple one is built.")]
    [SerializeField] private bool autoDesign;

    [Header("Your design (Auto Design off)")]
    [Tooltip("Scene object or prefab. The other fields must be inside it.")]
    [SerializeField] private Canvas canvas;
    [SerializeField] private Slider slider;
    [Tooltip("Text or TextMeshPro. Shows: Loading <Asset> : 100%")]
    [SerializeField] private Graphic loadingLabel;
    [Tooltip("Optional. Shows: 2/5")]
    [SerializeField] private Graphic stepLabel;
    [Tooltip("Brightens from 50% to 100% with the progress. Empty = the first Image in the canvas.")]
    [SerializeField] private Graphic background;
    [Tooltip("Optional. Rotates until the loading screen closes.")]
    [SerializeField] private RectTransform spinner;

    private string asset;
    private float sceneProgress, lastChange;
    private bool dirty;
    private int added, sceneWeight;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            // Back in the first scene: remove the extra copy of the design too.
            if (IsSceneObject(canvas)) Destroy(canvas.gameObject);
            Destroy(this);
            return;
        }
        Instance = this;
        transform.SetParent(null);
        DontDestroyOnLoad(gameObject);
        SetupUI();
        // The automatic design replaces the canvas, so any old reference is dropped.
        if (autoDesign || background == null) background = canvas.GetComponentInChildren<Image>(true);
        SetVisible(false);
    }

    private void Update()
    {
        if (!IsLoading || spinner == null) return;
        float delta = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        spinner.Rotate(0f, 0f, -SpinSpeed * delta);
    }

    // Keeps the game paused even if another script changes the time scale while loading.
    private void LateUpdate()
    {
        if (IsLoading) Time.timeScale = 0f;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (IsLoading) Time.timeScale = 1f; // never leave the game paused
        if (canvas != null && canvas.gameObject != gameObject) Destroy(canvas.gameObject);
    }

    #region API
    // False when already loading or the scene is not in the build list.
    public bool Load(string sceneName, string loadingText = "Asset", int expectedSteps = 0)
    {
        if (IsLoading) return false;
        if (string.IsNullOrEmpty(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"Scene '{sceneName}' is not in the build list.", this);
            return false;
        }
        Begin(loadingText);
        StartCoroutine(Run(SceneManager.LoadSceneAsync(sceneName), expectedSteps));
        return true;
    }

    public bool Load(int buildIndex, string loadingText = "Asset", int expectedSteps = 0)
    {
        if (IsLoading) return false;
        if (buildIndex < 0 || buildIndex >= SceneManager.sceneCountInBuildSettings)
        {
            Debug.LogError($"Scene index {buildIndex} is not in the build list.", this);
            return false;
        }
        Begin(loadingText);
        StartCoroutine(Run(SceneManager.LoadSceneAsync(buildIndex), expectedSteps));
        return true;
    }

    // Loading screen for work in the current scene, without loading another one.
    public bool Show(string loadingText = "Asset", int steps = 0)
    {
        if (IsLoading) return false;
        Begin(loadingText);
        StartCoroutine(Run(null, steps));
        return true;
    }

    // Steps are ignored when nothing is loading.
    public void AddStep(int count = 1)
    {
        if (!IsLoading || count <= 0) return;
        added += count;
        TotalStep = Mathf.Max(TotalStep, added);
        MarkChanged();
    }

    // loadingText, when given, replaces the name shown after "Loading".
    public void ReportStep(string loadingText = null, int count = 1)
    {
        if (!IsLoading || count <= 0) return;
        CurrentStep += count;
        if (!string.IsNullOrEmpty(loadingText)) asset = loadingText;
        MarkChanged();
    }
    #endregion

    #region Loading
    private void Begin(string loadingText)
    {
        IsLoading = true;
        Time.timeScale = 0f;
        asset = loadingText;
        CurrentStep = TotalStep = added = 0;
        Progress = sceneProgress = 0f;
        MarkChanged();
        SetVisible(true);
        Refresh();
    }

    private IEnumerator Run(AsyncOperation load, int expectedSteps)
    {
        sceneWeight = load != null ? 1 : 0;
        if (load == null)
        {
            TotalStep = added = Mathf.Max(0, expectedSteps);
        }
        else
        {
            load.allowSceneActivation = false;

            // Unity stops at 0.9 until activation is allowed.
            while (load.progress < 0.9f)
            {
                sceneProgress = load.progress / 0.9f;
                Animate(expectedSteps, false);
                yield return null;
            }

            // Drop anything reported by the old scene.
            CurrentStep = added = 0;
            TotalStep = Mathf.Max(0, expectedSteps);
            load.allowSceneActivation = true;
            while (!load.isDone) yield return null;
            sceneProgress = 1f;
            MarkChanged();
        }

        for (int i = 0; i < ActivationFrames; i++)
        {
            Animate(expectedSteps, false);
            yield return null;
        }

        lastChange = Time.unscaledTime;
        while (CurrentStep < TotalStep)
        {
            if (Time.unscaledTime - lastChange > StallTimeout)
            {
                Debug.LogWarning($"Loading stalled at step {CurrentStep}/{TotalStep}. Closing the screen.", this);
                break;
            }
            Animate(expectedSteps, false);
            yield return null;
        }

        while (Progress < 1f)
        {
            Animate(expectedSteps, true);
            yield return null;
        }

        // Final phase: hide the bar and counter, show the initializing text, and wait.
        ShowInitializing(true);
        yield return new WaitForSecondsRealtime(3);

        ShowInitializing(false);
        IsLoading = false;
        SetVisible(false);
        Time.timeScale = 1f;
    }

    private void ShowInitializing(bool on)
    {
        if (on)
        {
            SetText(loadingLabel, "Initializing Game...");
            SetText(stepLabel, "");
        }
        if (slider != null) slider.gameObject.SetActive(!on);
        if (stepLabel != null) stepLabel.gameObject.SetActive(!on);
    }

    private void MarkChanged()
    {
        dirty = true;
        lastChange = Time.unscaledTime;
    }

    // Called once per frame while loading.
    private void Animate(int expectedSteps, bool finished)
    {
        float target = 1f;
        if (!finished)
        {
            target = (sceneProgress * sceneWeight + Mathf.Min(CurrentStep, TotalStep))
                     / Mathf.Max(1f, sceneWeight + TotalStep);
            // Step count still unknown: keep room for steps added after activation.
            if (TotalStep == 0 && expectedSteps <= 0) target = sceneProgress * 0.5f;
            target = Mathf.Min(target, 0.99f);
        }

        float delta = Mathf.Min(Time.unscaledDeltaTime, 0.05f); // no jump after a slow frame
        float next = Mathf.MoveTowards(Progress, Mathf.Max(Progress, target), BarSpeed * delta);
        if (next != Progress)
        {
            Progress = next;
            dirty = true;
        }

        if (dirty) Refresh();
    }

    private void Refresh()
    {
        dirty = false;
        // Multiplies the image's own colour, so the Image component is left unchanged.
        if (background != null) background.canvasRenderer.SetColor(Color.Lerp(Color.gray, Color.white, Progress));
        if (slider != null) slider.value = Mathf.Lerp(slider.minValue, slider.maxValue, Progress);

        int percent = Mathf.FloorToInt(Progress * 100f);
        SetText(stepLabel, TotalStep > 0 ? $"{Mathf.Min(CurrentStep, TotalStep)}/{TotalStep}" : "");
        SetText(loadingLabel, $"Loading <{asset}> : {percent}%");
    }

    private static void SetText(Graphic label, string value)
    {
        if (label is Text text) { if (text.text != value) text.text = value; }
        else if (label is TMP_Text tmp) { if (tmp.text != value) tmp.text = value; }
    }
    #endregion

    #region UI
    private static bool IsSceneObject(Canvas target) => target != null && target.gameObject.scene.IsValid();

    private void SetupUI()
    {
        if (autoDesign)
        {
            // A prefab asset is only ignored. A scene object is removed.
            if (IsSceneObject(canvas) && canvas.gameObject != gameObject) Destroy(canvas.gameObject);
            BuildUI();
        }
        else if (canvas == null)
        {
            // Created by code (LoadingReport), so there is no design to use.
            Debug.LogWarning("LoadingHandler has no canvas assigned. Using the automatic design.", this);
            BuildUI();
        }
        else
        {
            if (!IsSceneObject(canvas)) canvas = Instantiate(canvas, transform);
            else if (canvas.gameObject != gameObject) canvas.transform.SetParent(transform, false);
            canvas.sortingOrder = short.MaxValue;
        }
    }

    private void SetVisible(bool visible)
    {
        if (canvas == null) return;
        // Works even if the object or the Canvas component was unticked in the editor.
        canvas.enabled = visible;
        // When this component sits on the canvas itself, the object must stay active.
        if (canvas.gameObject != gameObject) canvas.gameObject.SetActive(visible);
    }

    private void BuildUI()
    {
        var screen = new GameObject("LoadingCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        screen.transform.SetParent(transform, false);

        canvas = screen.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;

        CanvasScaler scaler = screen.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Full screen background. It also blocks clicks.
        RectTransform background = Box("Background", screen.transform, new Color(0.08f, 0.09f, 0.11f));
        Stretch(background);

        spinner = Box("Spinner", background, Color.white);
        Place(spinner, new Vector2(0f, 110f), new Vector2(60f, 60f));

        loadingLabel = Label("LoadingText", background, 40, new Vector2(0f, 10f));

        RectTransform bar = Box("Slider", background, new Color(1f, 1f, 1f, 0.15f));
        Place(bar, new Vector2(0f, -60f), new Vector2(800f, 24f));
        RectTransform fill = Box("Fill", bar, new Color(0.35f, 0.75f, 1f));
        Stretch(fill);

        slider = bar.gameObject.AddComponent<Slider>();
        slider.transition = Selectable.Transition.None;
        slider.interactable = false;
        slider.fillRect = fill;

        stepLabel = Label("StepText", background, 28, new Vector2(0f, -110f));
    }

    private static RectTransform Box(string name, Transform parent, Color color)
    {
        var box = new GameObject(name, typeof(RectTransform), typeof(Image));
        box.transform.SetParent(parent, false);
        box.GetComponent<Image>().color = color;
        return (RectTransform)box.transform;
    }

    private static Text Label(string name, Transform parent, int fontSize, Vector2 position)
    {
        var holder = new GameObject(name, typeof(RectTransform), typeof(Text));
        holder.transform.SetParent(parent, false);
        Place((RectTransform)holder.transform, position, new Vector2(1600f, 60f));

        Text text = holder.GetComponent<Text>();
#if UNITY_2022_2_OR_NEWER
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
        text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
        text.fontSize = fontSize;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.text = "";
        return text;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
    #endregion
}