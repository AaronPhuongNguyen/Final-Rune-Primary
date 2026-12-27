using UnityEngine;

public enum MoveMode
{
    PingPong, // bounces off the edges, like a TV "no signal" logo
    Linear,   // one direction, leaves the screen and comes back on the other side
    Random    // glides between random points
}

// Moves a UI element around inside its root. Add it to an Image or Text under your canvas.
// An element as large as the root (a background) is enlarged a little and drifts without showing gaps.
[RequireComponent(typeof(RectTransform))]
public sealed class CanvasAnimation : MonoBehaviour
{
    [SerializeField] private MoveMode mode = MoveMode.PingPong;
    [Tooltip("Empty = the parent.")]
    [SerializeField] private RectTransform root;
    [Tooltip("Canvas units per second.")]
    [SerializeField, Min(0f)] private float speed = 250f;
    [Tooltip("Gap kept from the edges (PingPong and Random).")]
    [SerializeField, Min(0f)] private float padding;

    [Tooltip("Full-screen images only: how far they can drift from the centre, in canvas units.")]
    [SerializeField, Min(0f)] private float backgroundTravel = 100f;

    [Header("Linear")]
    [Tooltip("Degrees. 0 = right, 90 = up.")]
    [SerializeField] private float angle;

    [Header("Random")]
    [Tooltip("Shortest and longest wait at each point, in seconds.")]
    [SerializeField] private Vector2 pause = new Vector2(0f, 0.5f);

    private RectTransform self;
    private Vector2 position, direction, target;
    private float wait;
    private bool started, covers; // covers = at least as large as the root
    private Vector3 baseScale;

    private void Awake()
    {
        self = (RectTransform)transform;
        baseScale = self.localScale;
        if (root == null) root = transform.parent as RectTransform;
        if (root == null)
        {
            Debug.LogWarning("CanvasAnimation needs a parent RectTransform.", this);
            enabled = false;
        }
    }

    // Restarts every time the loading screen is shown.
    private void OnEnable() => started = false;

    // Can be bound to a button event.
    public void SetMode(int value)
    {
        mode = (MoveMode)Mathf.Clamp(value, 0, 2);
        started = false;
    }

    private void Update()
    {
        // Sizes are read each frame, so resolution changes are handled.
        FitBackground();
        GetLimits(out Vector2 min, out Vector2 max);
        if (!started) Begin(min, max);

        // Unscaled and capped: keeps moving when paused, no jump after a slow frame.
        float delta = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

        switch (mode)
        {
            case MoveMode.PingPong: Bounce(min, max, delta); break;
            // Wrapping a background would show a gap, so it bounces instead.
            case MoveMode.Linear when covers: Bounce(min, max, delta); break;
            case MoveMode.Linear: Wrap(min, max, delta); break;
            default: Wander(min, max, delta); break;
        }

        self.localPosition = new Vector3(position.x, position.y, self.localPosition.z);
    }

    private void Begin(Vector2 min, Vector2 max)
    {
        started = true;
        wait = 0f;
        position = RandomPoint(min, max);
        target = RandomPoint(min, max);
        // PingPong starts on one of the four diagonals.
        float degrees = mode == MoveMode.Linear ? angle : RNG.GetInt(0, 4) * 90f + 45f;
        float radians = degrees * Mathf.Deg2Rad;
        direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
    }

    private void Bounce(Vector2 min, Vector2 max, float delta)
    {
        position += direction * (speed * delta);

        if (position.x <= min.x) direction.x = Mathf.Abs(direction.x);
        else if (position.x >= max.x) direction.x = -Mathf.Abs(direction.x);
        if (position.y <= min.y) direction.y = Mathf.Abs(direction.y);
        else if (position.y >= max.y) direction.y = -Mathf.Abs(direction.y);

        position.x = Mathf.Clamp(position.x, min.x, max.x);
        position.y = Mathf.Clamp(position.y, min.y, max.y);
    }

    private void Wrap(Vector2 min, Vector2 max, float delta)
    {
        position += direction * (speed * delta);

        if (position.x > max.x) position.x = min.x;
        else if (position.x < min.x) position.x = max.x;
        if (position.y > max.y) position.y = min.y;
        else if (position.y < min.y) position.y = max.y;
    }

    private void Wander(Vector2 min, Vector2 max, float delta)
    {
        if (wait > 0f)
        {
            wait -= delta;
            return;
        }

        target.x = Mathf.Clamp(target.x, min.x, max.x);
        target.y = Mathf.Clamp(target.y, min.y, max.y);
        position = Vector2.MoveTowards(position, target, speed * delta);

        if ((target - position).sqrMagnitude > 0.01f) return;
        target = RandomPoint(min, max);
        wait = RNG.GetFloat(pause.x, pause.y);
    }

    private static Vector2 RandomPoint(Vector2 min, Vector2 max) =>
        new Vector2(RNG.GetFloat(min.x, max.x), RNG.GetFloat(min.y, max.y));

    // Gives a full-screen element room to move.
    private void FitBackground()
    {
        Vector2 area = root.rect.size;
        Vector2 own = Vector2.Scale(self.rect.size, baseScale);
        covers = own.x >= area.x - 1f && own.y >= area.y - 1f && own.x > 0f && own.y > 0f;

        float zoom = 1f;
        if (covers)
            zoom = Mathf.Max(1f, Mathf.Max((area.x + 2f * backgroundTravel) / own.x, (area.y + 2f * backgroundTravel) / own.y));
        self.localScale = new Vector3(baseScale.x * zoom, baseScale.y * zoom, baseScale.z);
    }

    // Range of positions for this element. Linear lets a small one leave the root completely.
    private void GetLimits(out Vector2 min, out Vector2 max)
    {
        Rect area = root.rect, own = self.rect;
        Vector3 scale = self.localScale;
        Vector2 low = Vector2.Scale(own.min, scale), high = Vector2.Scale(own.max, scale);

        if (mode == MoveMode.Linear && !covers)
        {
            min = area.min - high;
            max = area.max - low;
            return;
        }

        Vector2 gap = covers ? Vector2.zero : new Vector2(padding, padding);
        min = area.min - low + gap;
        max = area.max - high - gap;
        // Element larger than the root: the range flips, and it pans while still covering that axis.
        if (min.x > max.x) (min.x, max.x) = (max.x, min.x);
        if (min.y > max.y) (min.y, max.y) = (max.y, min.y);
    }
}