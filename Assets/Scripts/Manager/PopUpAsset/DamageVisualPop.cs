using TMPro;
using UnityEngine;

// Base of every popup. Put it on any UI prefab, or inherit from it for icons, bars, prompts...
public class PopupView : MonoBehaviour
{
    [SerializeField] private TMP_Text label; // optional

    public TMP_Text Label => label;
    public bool IsDone => elapsed >= lifetime;
    internal PopupView Source { get; set; } // prefab it was made from, the pool key

    private RectTransform rect;
    private CanvasGroup group;
    private TMP_FontAsset defaultFont;
    private Color defaultColor;
    private string defaultText;
    private Vector3 baseScale;

    private PopupAnchor anchor;
    private Transform target;
    private Vector3 worldPosition, offset;
    private Vector2 start, travel;
    private AnimationCurve rise, scale, alpha;
    private float elapsed, lifetime, size;

    private void Init()
    {
        if (rect != null) return;
        rect = (RectTransform)transform;
        baseScale = rect.localScale;
        if (!TryGetComponent(out group)) group = gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;

        if (label == null) label = GetComponentInChildren<TMP_Text>(true);
        if (label == null) return;
        defaultFont = label.font;
        defaultColor = label.color;
        defaultText = label.text;
    }

    internal void Play(PopupAnchor popupAnchor, Vector3 worldOffset, Vector2 startOffset, Vector2 movement,
        float duration, float sizeScale, AnimationCurve riseCurve, AnimationCurve scaleCurve,
        AnimationCurve alphaCurve)
    {
        Init();
        anchor = popupAnchor;
        target = anchor.Target;
        worldPosition = anchor.Position;
        offset = worldOffset;
        start = startOffset;
        travel = movement;
        lifetime = duration;
        size = sizeScale;
        rise = riseCurve;
        scale = scaleCurve;
        alpha = alphaCurve;
        elapsed = 0f;

        if (label != null) // pooled popups must not keep old content
        {
            label.font = defaultFont;
            label.color = defaultColor;
            label.text = defaultText;
        }

        gameObject.SetActive(true);
        Animate();
        OnPlay();
    }

    public void SetText(string text, Color color, TMP_FontAsset font = null)
    {
        if (label == null) return;
        if (font != null) label.font = font;
        label.text = text;
        label.color = color;
    }

    internal void Tick(float dt)
    {
        elapsed += dt;
        Animate();
    }

    private void Animate()
    {
        float t = Mathf.Clamp01(elapsed / lifetime);
        rect.localScale = baseScale * (size * scale.Evaluate(t));
        group.alpha = alpha.Evaluate(t);
    }

    // Follows the target. Once it is destroyed or disabled, the last position is kept,
    // so a pooled enemy respawning elsewhere doesn't drag the popup with it.
    internal Vector3 UpdateWorldPosition()
    {
        if (target != null && target.gameObject.activeInHierarchy) worldPosition = target.position;
        else target = null;
        return worldPosition + offset;
    }

    internal void SetCanvasPosition(Vector2 local, bool visible)
    {
        float height = rise.Evaluate(Mathf.Clamp01(elapsed / lifetime));
        rect.localPosition = local + start + travel * height;
        group.alpha = visible ? alpha.Evaluate(Mathf.Clamp01(elapsed / lifetime)) : 0f;
    }

    internal void Release()
    {
        target = null;
        OnRelease();
        gameObject.SetActive(false);
    }

    protected virtual void OnPlay() { }
    protected virtual void OnRelease() { }
}


public enum PopupSize { Default, Small, Medium, Large }

// Where a popup sits in the world. A Vector3 stays put, a Component (Transform, Pawn...) is followed.
public readonly struct PopupAnchor
{
    public readonly Vector3 Position;
    public readonly Transform Target;

    private PopupAnchor(Vector3 position, Transform target)
    {
        Position = position;
        Target = target;
    }

    public static implicit operator PopupAnchor(Vector3 position) => new PopupAnchor(position, null);
    public static implicit operator PopupAnchor(Vector2 position) => new PopupAnchor(position, null);

    public static implicit operator PopupAnchor(Component target)
        => target != null
            ? new PopupAnchor(target.transform.position, target.transform)
            : new PopupAnchor(Vector3.zero, null);
}