using System.Collections.Generic;
using UnityEngine;

// Lays a dark, stretched copy of the sprite on the ground, away from the light.
[RequireComponent(typeof(SpriteRenderer))]
public class ShadowCaster : MonoBehaviour, IChunkItem
{
    [Tooltip("Turn on for anything that moves.")]
    [SerializeField] private bool dynamic;
    [Tooltip("Height of the shadow compared with the sprite.")]
    [SerializeField, Range(0.1f, 2f)] private float heightScale = 1f;

    [Tooltip("Fine-tune the feet, as a fraction of the visible width and height.")]
    [SerializeField] private Vector2 feetOffset;

    // Visible (non-transparent) part of each sprite, in sprite pixels.
    private static readonly Dictionary<Sprite, Rect> visibleRects = new Dictionary<Sprite, Rect>();
    private static readonly Dictionary<Texture, Material> materials = new Dictionary<Texture, Material>();
    private static readonly int[] Triangles = { 0, 1, 2, 0, 2, 3 };
    private static readonly Vector3[] vertices = new Vector3[4];
    private static readonly Vector2[] uvs = new Vector2[4];
    private static readonly Color[] colors = new Color[4];

    private SpriteRenderer body;
    private MeshRenderer view;
    private Mesh mesh;
    private bool built;
    private (Vector2 feet, Vector2 tip, float width, float dark, Sprite sprite, bool flip) last;

    internal int Index = -1; // slot in the manager's list

    public Vector2 Position => transform.position;
    public bool IsDynamic => dynamic;

    private void OnEnable()
    {
        if (body == null) body = GetComponent<SpriteRenderer>();
        ChunkManager world = ChunkManager.Instance;
        if (world != null) world.Register(this);
    }

    private void OnDisable()
    {
        ChunkManager world = ChunkManager.Existing;
        if (world != null) world.Unregister(this);
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (view != null) Destroy(view.gameObject);
    }

    public void SetVisible(bool visible)
    {
        ChunkManager world = ChunkManager.Existing;
        if (world == null) return;

        if (visible) world.Track(this);
        else
        {
            world.Untrack(this);
            Hide();
        }
    }

    private void Hide()
    {
        if (view != null) view.enabled = false;
    }

    // Called by ChunkManager. The mesh is rebuilt only when something changed.
    internal void Refresh(Shadow_Settings settings)
    {
        Sprite sprite = body.sprite;
        if (sprite == null || !body.enabled)
        {
            Hide();
            return;
        }

        // Measured from the pivot, so it scales with the object.
        Rect shape = VisibleRect(sprite);
        Vector2 scale = transform.lossyScale;
        scale = new Vector2(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
        Vector2 local = (new Vector2(shape.center.x, shape.yMin) - sprite.pivot) / sprite.pixelsPerUnit;
        if (body.flipX) local.x = -local.x;
        Vector2 size = Vector2.Scale(shape.size / sprite.pixelsPerUnit, scale);
        Vector2 feet = (Vector2)transform.position + Vector2.Scale(local, scale) + Vector2.Scale(feetOffset, size);

        if (!LightSource.Sample(feet, out Vector2 direction, out float length, out float dark))
        {
            Hide();
            return;
        }

        Vector2 tip = direction * (size.y * heightScale * length);
        (Vector2 feet, Vector2 tip, float width, float dark, Sprite sprite, bool flip) now =
            (feet, tip, size.x, dark, sprite, body.flipX);
        if (built && (now.feet - last.feet).sqrMagnitude < 0.0004f && (now.tip - last.tip).sqrMagnitude < 0.0025f
            && Mathf.Abs(now.dark - last.dark) < 0.02f && now.width == last.width
            && now.sprite == last.sprite && now.flip == last.flip)
        {
            view.enabled = true;
            return;
        }

        Build(settings, sprite, shape, feet, direction, tip, size.x, dark);
        last = now;
        built = true;
        view.enabled = true;
    }

    private void Build(Shadow_Settings settings, Sprite sprite, Rect shape, Vector2 feet, Vector2 direction,
        Vector2 tip, float width, float dark)
    {
        if (view == null) CreateView(settings.SortingOrder);

        // The base stays almost flat on the ground, with a slight tilt for sideways shadows.
        Vector2 side = new Vector2(1f, -0.3f * direction.x) * (width * 0.5f);

        vertices[0] = -side;
        vertices[1] = tip - side * settings.TipWidth;
        vertices[2] = tip + side * settings.TipWidth;
        vertices[3] = side;

        // Only the visible part of the sprite goes into the shadow.
        Vector2 corner = sprite.textureRect.position - sprite.textureRectOffset;
        Texture texture = sprite.texture;
        float left = (corner.x + shape.xMin) / texture.width, right = (corner.x + shape.xMax) / texture.width;
        float bottom = (corner.y + shape.yMin) / texture.height, top = (corner.y + shape.yMax) / texture.height;
        if (body.flipX) (left, right) = (right, left);
        uvs[0] = new Vector2(left, bottom);
        uvs[1] = new Vector2(left, top);
        uvs[2] = new Vector2(right, top);
        uvs[3] = new Vector2(right, bottom);

        colors[0] = colors[3] = new Color(0f, 0f, 0f, dark);
        colors[1] = colors[2] = new Color(0f, 0f, 0f, dark * settings.TipFade);

        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.triangles = Triangles;
        mesh.RecalculateBounds();

        view.transform.position = feet;
        // One material per texture, so shadows can batch.
        if (!materials.TryGetValue(texture, out Material material) || material == null)
            materials[texture] = material = new Material(Shader.Find("Sprites/Default")) { mainTexture = texture };
        view.sharedMaterial = material;
    }

    // Scanned once per sprite. Without Read/Write, the sprite's outline mesh is used instead.
    private static Rect VisibleRect(Sprite sprite)
    {
        if (visibleRects.TryGetValue(sprite, out Rect cached)) return cached;

        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = -min;
        if (sprite.texture.isReadable)
        {
            Rect t = sprite.textureRect;
            int width = (int)t.width, height = (int)t.height;
            Color[] pixels = sprite.texture.GetPixels((int)t.x, (int)t.y, width, height);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a < 0.1f) continue;
                var p = new Vector2(i % width, i / width) + sprite.textureRectOffset;
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p + Vector2.one);
            }
        }
        else
        {
            foreach (Vector2 vertex in sprite.vertices)
            {
                Vector2 p = vertex * sprite.pixelsPerUnit + sprite.pivot;
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
        }

        Rect result = max.x > min.x
            ? Rect.MinMaxRect(min.x, min.y, max.x, max.y)
            : new Rect(Vector2.zero, sprite.rect.size);
        visibleRects[sprite] = result;
        return result;
    }

    private void CreateView(int sortingOrder)
    {
        // Not a child, so the object's rotation and scale don't affect the shadow.
        var shadow = new GameObject("Shadow", typeof(MeshFilter), typeof(MeshRenderer));
        shadow.transform.SetParent(ChunkManager.Existing.transform, true);
        mesh = new Mesh { name = "Shadow" };
        mesh.MarkDynamic();
        shadow.GetComponent<MeshFilter>().sharedMesh = mesh;
        view = shadow.GetComponent<MeshRenderer>();
        view.sortingOrder = sortingOrder;
    }
}