using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class PopUpManager : MonoBehaviour, ITick, ILateTick
{
    #region Inspector
    [Header("Canvas")]
    [Tooltip("Parent of the popups. Empty = this object, which must be inside the popup canvas.")]
    [SerializeField] private RectTransform popupRoot;
    [Tooltip("Camera that sees the game world. Empty = Camera.main.")]
    [SerializeField] private Camera worldCamera;

    [Header("Prefab & Pool")]
    [Tooltip("Used for text and damage. A plain one is created if empty.")]
    [SerializeField] private PopupView textPrefab;
    [SerializeField, Min(0)] private int prewarm = 30;
    [SerializeField, Min(1)] private int maxActive = 100;

    [Header("Size (reference font size x multiplier)")]
    [Tooltip("Font size of the created plain popup. A prefab keeps its own.")]
    [SerializeField, Min(1f)] private float referenceFontSize = 36f;
    [SerializeField, Min(0.1f)] private float defaultScale = 1f;
    [SerializeField, Min(0.1f)] private float smallScale = 0.75f;
    [SerializeField, Min(0.1f)] private float mediumScale = 1.25f;
    [SerializeField, Min(0.1f)] private float largeScale = 1.6f;
    [SerializeField, Min(0.1f)] private float critScale = 1.45f; // on top of the size

    [Header("Fonts (empty = prefab font)")]
    [SerializeField] private TMP_FontAsset normalFont;
    [SerializeField] private TMP_FontAsset critFont;

    [Header("Colors")]
    [SerializeField] private Color textColor = Color.white;
    [SerializeField] private Color physicalColor = new Color(1f, 0.25f, 0.2f);
    [SerializeField] private Color magicalColor = new Color(0.75f, 0.35f, 1f);
    [SerializeField] private Color trueColor = Color.white;
    [SerializeField] private Color anomalyColor = Color.gray;
    [SerializeField] private Color healColor = new Color(0.35f, 1f, 0.45f);

    [Header("Animation (time 0 to 1)")]
    [SerializeField, Min(0.1f)] private float lifetime = 0.8f;
    [SerializeField, Min(0.1f)] private float critLifetime = 1.1f;
    [SerializeField]
    private AnimationCurve riseCurve = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f));
    [SerializeField]
    private AnimationCurve scaleCurve = new AnimationCurve(
        new Keyframe(0f, 0.5f), new Keyframe(0.15f, 1.2f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.85f));
    [SerializeField]
    private AnimationCurve critScaleCurve = new AnimationCurve(
        new Keyframe(0f, 2.2f), new Keyframe(0.15f, 0.9f), new Keyframe(0.25f, 1.15f), new Keyframe(1f, 1f));
    [SerializeField]
    private AnimationCurve alphaCurve = new AnimationCurve(
        new Keyframe(0f, 1f, 0f, 0f), new Keyframe(0.6f, 1f, 0f, 0f), new Keyframe(1f, 0f));

    [Header("Placement")]
    [SerializeField] private Vector2 worldOffset = new Vector2(0f, 0.5f); // world units
    [SerializeField] private Vector2 spread = new Vector2(30f, 15f);       // canvas units
    [SerializeField] private float riseDistance = 80f;                     // canvas units
    [SerializeField] private float drift = 30f;                            // canvas units
    #endregion

    private static PopUpManager instance;
    private Canvas canvas;
    private readonly Dictionary<PopupView, Stack<PopupView>> pools = new Dictionary<PopupView, Stack<PopupView>>();
    private readonly List<PopupView> active = new List<PopupView>(); // oldest first

    #region Unity & Tick
    private void Awake()
    {
        instance = this;
        if (popupRoot == null) popupRoot = transform as RectTransform;
        if (worldCamera == null) worldCamera = Camera.main;
        if (popupRoot != null) canvas = popupRoot.GetComponentInParent<Canvas>();

        if (canvas == null)
        {
            Debug.LogError($"{nameof(PopUpManager)}: popupRoot must be inside a Canvas.", this);
            enabled = false;
            return;
        }

        if (textPrefab == null) textPrefab = CreatePlainTemplate();

        Stack<PopupView> pool = PoolOf(textPrefab);
        for (int i = 0; i < prewarm; i++) pool.Push(Create(textPrefab));
    }

    private void OnEnable() => TickManager.AddTick(this);

    private void OnDisable()
    {
        TickManager.RemoveTick(this);
        ReleaseAll();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    public void Tick(float dt)
    {
        for (int i = active.Count - 1; i >= 0; i--)
        {
            active[i].Tick(dt);
            if (active[i].IsDone) Release(i);
        }
    }

    // After the camera and targets have moved, so popups don't jitter.
    public void LateTick(float dt)
    {
        foreach (var view in active) Place(view);
    }
    #endregion

    #region API - Any Popup
    // Shows any popup prefab. setup fills in its content (icon, bar value...).
    public static T Show<T>(T prefab, PopupAnchor anchor, PopupSize size = PopupSize.Default,
        Action<T> setup = null, float? duration = null) where T : PopupView
    {
        if (!Ready || prefab == null) return null;

        T view = (T)instance.Spawn(prefab, anchor, size, false, duration);
        setup?.Invoke(view);
        return view;
    }

    public static void Clear()
    {
        if (instance != null) instance.ReleaseAll();
    }
    #endregion

    #region API - Text
    // For "Miss", "Immune", "Level Up"...
    public static PopupView ShowText(string text, PopupAnchor anchor, PopupSize size = PopupSize.Default)
        => Ready ? ShowText(text, instance.textColor, anchor, size) : null;

    public static PopupView ShowText(string text, Color color, PopupAnchor anchor,
        PopupSize size = PopupSize.Default, float? duration = null)
        => Ready ? instance.SpawnText(text, color, anchor, size, false, duration) : null;
    #endregion

    #region API - Damage & Heal
    public static void ShowDamage(in DamageResult result, PopupAnchor anchor, PopupSize size = PopupSize.Default)
    {
        if (result.Victim == null || result.FinalDamage <= 0f) return;
        ShowDamage(result.FinalDamage, result.DamageCategory, anchor, result.IsCrit, size);
    }

    public static void ShowDamage(float amount, DamageType type, PopupAnchor anchor,
        bool crit = false, PopupSize size = PopupSize.Default)
    {
        if (Ready) instance.SpawnText(Format(amount), instance.ColorOf(type), anchor, size, crit);
    }

    public static void ShowDamage(float amount, DamageType type, PopupAnchor anchor, PopupSize size)
        => ShowDamage(amount, type, anchor, false, size);

    public static void ShowHeal(float amount, PopupAnchor anchor, PopupSize size = PopupSize.Default)
    {
        if (Ready) instance.SpawnText("+" + Format(amount), instance.healColor, anchor, size, false);
    }
    #endregion

    #region Spawn & Pool
    private static bool Ready => instance != null && instance.isActiveAndEnabled;

    private PopupView SpawnText(string text, Color color, PopupAnchor anchor, PopupSize size,
        bool crit, float? duration = null)
    {
        PopupView view = Spawn(textPrefab, anchor, size, crit, duration);
        view.SetText(text, color, crit ? critFont : normalFont);
        return view;
    }

    private PopupView Spawn(PopupView prefab, PopupAnchor anchor, PopupSize size, bool crit, float? duration)
    {
        if (active.Count >= maxActive) Release(0); // drop the oldest

        Stack<PopupView> pool = PoolOf(prefab);
        PopupView view = pool.Count > 0 ? pool.Pop() : Create(prefab);
        active.Add(view);

        view.Play(anchor, worldOffset,
            new Vector2(RNG.GetFloat(-spread.x, spread.x), RNG.GetFloat(-spread.y, spread.y)),
            new Vector2(RNG.GetFloat(-drift, drift), riseDistance),
            Mathf.Max(0.1f, duration ?? (crit ? critLifetime : lifetime)),
            ScaleOf(size) * (crit ? critScale : 1f),
            riseCurve, crit ? critScaleCurve : scaleCurve, alphaCurve);

        view.transform.SetAsLastSibling(); // newest on top
        Place(view);
        return view;
    }

    // World position -> screen position -> position on the popup canvas.
    private void Place(PopupView view)
    {
        if (worldCamera == null) return;

        Vector3 screen = worldCamera.WorldToScreenPoint(view.UpdateWorldPosition());
        Camera canvasCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

        bool visible = screen.z > 0f; // false when behind the camera
        visible &= RectTransformUtility.ScreenPointToLocalPointInRectangle(
            popupRoot, screen, canvasCamera, out Vector2 local);

        view.SetCanvasPosition(local, visible);
    }

    private Stack<PopupView> PoolOf(PopupView prefab)
    {
        if (!pools.TryGetValue(prefab, out var pool)) pools[prefab] = pool = new Stack<PopupView>();
        return pool;
    }

    private PopupView Create(PopupView prefab)
    {
        PopupView view = Instantiate(prefab, popupRoot);
        view.Source = prefab;
        view.gameObject.SetActive(false);
        return view;
    }

    private PopupView CreatePlainTemplate()
    {
        var go = new GameObject("TextPopup", typeof(RectTransform));
        go.SetActive(false);
        go.transform.SetParent(popupRoot, false);

        var text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = referenceFontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.raycastTarget = false;
        return go.AddComponent<PopupView>();
    }

    private void Release(int index)
    {
        PopupView view = active[index];
        active.RemoveAt(index);
        if (view == null) return;

        view.Release();
        PoolOf(view.Source).Push(view);
    }

    private void ReleaseAll()
    {
        for (int i = active.Count - 1; i >= 0; i--) Release(i);
    }
    #endregion

    #region Helpers
    private float ScaleOf(PopupSize size) => size switch
    {
        PopupSize.Small => smallScale,
        PopupSize.Medium => mediumScale,
        PopupSize.Large => largeScale,
        _ => defaultScale
    };

    private Color ColorOf(DamageType type) => type switch
    {
        DamageType.Physical => physicalColor,
        DamageType.Magical => magicalColor,
        DamageType.Anomaly => anomalyColor,
        _ => trueColor
    };

    // 7 -> "7", 12500 -> "12.5K"
    private static string Format(float amount)
    {
        int value = Mathf.Max(1, Mathf.RoundToInt(amount));
        return value >= 10000 ? (value / 1000f).ToString("0.#") + "K" : value.ToString();
    }
    #endregion

    #region Tests
    [ContextMenu("Test/All Sizes")]
    private void TestSizes()
    {
        if (!Application.isPlaying || worldCamera == null) return;

        Vector3 center = worldCamera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, 10f));
        foreach (PopupSize size in Enum.GetValues(typeof(PopupSize)))
            ShowText(size.ToString(), center + Vector3.up * (int)size, size);
    }
    #endregion
}