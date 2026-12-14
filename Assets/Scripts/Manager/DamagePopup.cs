using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class DamagePopUpManager : MonoBehaviour, ITick
{
    [Header("Canvas")]
    [Tooltip("Parent of the popups. Empty = this object, which must be inside the popup canvas.")]
    [SerializeField] private RectTransform popupRoot;
    [Tooltip("Camera that sees the game world. Empty = Camera.main.")]
    [SerializeField] private Camera worldCamera;

    [Header("Prefab & Pool")]
    [Tooltip("Optional. A plain one is created if empty.")]
    [SerializeField] private DamageVisualPop prefab;
    [SerializeField, Min(0)] private int prewarm = 30;
    [SerializeField, Min(1)] private int maxActive = 100;

    [Header("Fonts (empty = prefab font)")]
    [SerializeField] private TMP_FontAsset normalFont;
    [SerializeField] private TMP_FontAsset critFont;
    [SerializeField, Min(1f)] private float normalFontSize = 36f;
    [SerializeField, Min(1f)] private float critFontSize = 52f;

    [Header("Colors")]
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

    private static DamagePopUpManager instance;
    private Canvas canvas;

    private readonly Stack<DamageVisualPop> pool = new Stack<DamageVisualPop>();
    private readonly List<DamageVisualPop> active = new List<DamageVisualPop>(); // oldest first

    #region Unity & Tick
    private void Awake()
    {
        instance = this;
        if (popupRoot == null) popupRoot = transform as RectTransform;
        if (worldCamera == null) worldCamera = Camera.main;
        if (popupRoot != null) canvas = popupRoot.GetComponentInParent<Canvas>();

        if (canvas == null)
        {
            Debug.LogError("DamagePopUpManager: popupRoot must be inside a Canvas.", this);
            enabled = false;
            return;
        }
        for (int i = 0; i < prewarm; i++) pool.Push(Create());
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
            var pop = active[i];
            pop.Tick(dt);
            if (pop.IsDone) Release(i);
        }
    }

    // Runs after the camera has moved, so popups stay on their world position without jitter.
    private void LateUpdate()
    {
        for (int i = 0; i < active.Count; i++) Place(active[i]);
    }
    #endregion

    #region Static API
    public static void Show(in DamageResult result, Vector3 position)
    {
        if (result.Victim == null || result.FinalDamage <= 0f) return;
        ShowDamage(result.FinalDamage, result.DamageCategory, position, result.IsCrit);
    }

    public static void ShowDamage(float amount, DamageType type, Vector3 position, bool crit = false)
    {
        if (!Ready) return;
        string text = Format(amount);
        instance.Spawn(text, instance.ColorOf(type), position, crit);
    }

    public static void ShowHeal(float amount, Vector3 position)
    {
        if (Ready) instance.Spawn("+" + Format(amount), instance.healColor, position, false);
    }

    // For "Miss", "Immune", "Blocked"...
    public static void ShowText(string text, Color color, Vector3 position)
    {
        if (Ready) instance.Spawn(text, color, position, false);
    }

    public static void Clear()
    {
        if (instance != null) instance.ReleaseAll();
    }

    private static bool Ready => instance != null && instance.isActiveAndEnabled;
    #endregion

    #region Spawn & Pool
    private void Spawn(string text, Color color, Vector3 position, bool crit)
    {
        // At the limit, the oldest popup is reused.
        if (active.Count >= maxActive) Release(0);

        var pop = pool.Count > 0 ? pool.Pop() : Create();
        active.Add(pop);

        Vector3 anchor = position + (Vector3)worldOffset;
        Vector2 start = new Vector2(Random.Range(-spread.x, spread.x), Random.Range(-spread.y, spread.y));
        Vector2 travel = new Vector2(Random.Range(-drift, drift), riseDistance);

        pop.Play(text, color,
            crit ? critFont : normalFont,
            crit ? critFontSize : normalFontSize,
            crit, anchor, start, travel,
            crit ? critLifetime : lifetime,
            riseCurve, crit ? critScaleCurve : scaleCurve, alphaCurve);

        pop.transform.SetAsLastSibling(); // newest on top
        Place(pop);
    }

    // World position -> screen position -> position on the popup canvas.
    private void Place(DamageVisualPop pop)
    {
        if (worldCamera == null) return;

        Vector3 screen = worldCamera.WorldToScreenPoint(pop.WorldAnchor);
        Camera canvasCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

        bool visible = screen.z > 0f; // false when behind the camera
        visible &= RectTransformUtility.ScreenPointToLocalPointInRectangle(
            popupRoot, screen, canvasCamera, out Vector2 local);

        pop.SetPosition(local, visible);
    }

    private DamageVisualPop Create()
    {
        var pop = prefab != null
            ? Instantiate(prefab, popupRoot)
            : new GameObject("DamagePop").AddComponent<DamageVisualPop>();
        pop.transform.SetParent(popupRoot, false);
        pop.gameObject.SetActive(false);
        return pop;
    }

    private void Release(int index)
    {
        var pop = active[index];
        active.RemoveAt(index);
        if (pop == null) return;

        pop.gameObject.SetActive(false);
        pool.Push(pop);
    }

    private void ReleaseAll()
    {
        for (int i = active.Count - 1; i >= 0; i--) Release(i);
    }
    #endregion

    #region Helpers
    private Color ColorOf(DamageType type) => type switch
    {
        DamageType.Physical => physicalColor,
        DamageType.Magical => magicalColor,
        DamageType.True => trueColor,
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

    #region Context Menu Tests
    [ContextMenu("Test/Physical")] private void TestPhysical() => Test(DamageType.Physical, false);
    [ContextMenu("Test/Magical")] private void TestMagical() => Test(DamageType.Magical, false);
    [ContextMenu("Test/True")] private void TestTrue() => Test(DamageType.True, false);
    [ContextMenu("Test/Anomaly")] private void TestAnomaly() => Test(DamageType.Anomaly, false);
    [ContextMenu("Test/Crit")] private void TestCrit() => Test(DamageType.Physical, true);
    [ContextMenu("Test/Heal")] private void TestHeal() => ShowHeal(25, TestPosition);

    [ContextMenu("Test/Burst")]
    private void TestBurst()
    {
        for (int i = 0; i < 30; i++)
            Test((DamageType)Random.Range(0, 4), Random.value < 0.2f);
    }

    private Vector3 TestPosition => worldCamera != null
        ? worldCamera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, 10f))
        : Vector3.zero;

    // Spawns in the middle of the camera view.
    private void Test(DamageType type, bool crit)
    {
        if (!Application.isPlaying) return;
        ShowDamage(Random.Range(5, 200), type, TestPosition, crit);
    }
    #endregion
}