using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The popup prefab (UI). DamagePopUpManager spawns, ticks, places and recycles it.
[RequireComponent(typeof(TextMeshProUGUI))]
public class DamageVisualPop : MonoBehaviour, ITick
{
    [SerializeField] private Image critIcon; // child image, shown only on crit
    [Tooltip("Keep the icon just left of the number, whatever its length.")]
    [SerializeField] private bool iconBesideText = true;
    [SerializeField] private float iconSpacing = 4f;

    private TextMeshProUGUI label;
    private TMP_FontAsset defaultFont;
    private Vector3 baseScale;
    private Vector2 start, travel;
    private float lifetime, elapsed, iconAlpha;
    private AnimationCurve rise, scale, alpha;

    public bool IsDone => elapsed >= lifetime;
    public Vector3 WorldAnchor { get; private set; }

    // Also runs for pooled objects, which are deactivated right after creation.
    private void Cache()
    {
        if (label != null) return;
        label = GetComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.raycastTarget = false; // must not block attack clicks
        defaultFont = label.font;
        baseScale = transform.localScale;

        if (critIcon == null) return;
        critIcon.raycastTarget = false;
        iconAlpha = critIcon.color.a;
    }

    public void Play(string text, Color color, TMP_FontAsset font, float size, bool crit,
        Vector3 worldAnchor, Vector2 from, Vector2 offset, float duration,
        AnimationCurve riseCurve, AnimationCurve scaleCurve, AnimationCurve alphaCurve)
    {
        gameObject.SetActive(true);
        Cache();

        label.font = font != null ? font : defaultFont;
        label.fontSize = size;
        label.color = color;
        label.text = text;

        WorldAnchor = worldAnchor;
        start = from;
        travel = offset;
        lifetime = duration;
        elapsed = 0f;
        rise = riseCurve;
        scale = scaleCurve;
        alpha = alphaCurve;

        ShowCritIcon(crit);
        Apply(0f);
    }

    public void Tick(float dt)
    {
        elapsed += dt;
        Apply(Mathf.Clamp01(elapsed / lifetime));
    }

    // canvasPoint is where the world anchor is on the canvas right now.
    public void SetPosition(Vector2 canvasPoint, bool visible)
    {
        float t = Mathf.Clamp01(elapsed / lifetime);
        Vector2 offset = start + new Vector2(travel.x * t, travel.y * rise.Evaluate(t));
        transform.localPosition = canvasPoint + offset;

        label.enabled = visible;
        if (critIcon != null) critIcon.enabled = visible;
    }

    private void ShowCritIcon(bool crit)
    {
        if (critIcon == null) return;
        critIcon.gameObject.SetActive(crit);
        if (!crit || !iconBesideText) return;

        RectTransform icon = critIcon.rectTransform;
        float x = -(label.preferredWidth + icon.rect.width) * 0.5f - iconSpacing;
        icon.localPosition = new Vector3(x, icon.localPosition.y, 0f);
    }

    private void Apply(float t)
    {
        transform.localScale = baseScale * scale.Evaluate(t);

        float a = alpha.Evaluate(t);
        label.alpha = a;

        if (critIcon == null) return;
        Color c = critIcon.color;
        c.a = iconAlpha * a;
        critIcon.color = c;
    }
}