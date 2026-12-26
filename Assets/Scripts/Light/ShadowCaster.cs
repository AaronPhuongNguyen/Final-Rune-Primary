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
        WorldManager world = WorldManager.Instance;
        if (world != null) world.Register(this);
    }

    private void OnDisable()
    {
        WorldManager world = WorldManager.Existing;
        if (world != null) world.Unregister(this);
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (view != null) Destroy(view.gameObject);
    }

    public void SetVisible(bool visible)
    {
        WorldManager world = WorldManager.Existing;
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

    // Called by WorldManager. The mesh is rebuilt only when something changed.
    internal void Refresh(Shadow_Settings settings)
    {
        Sprite sprite = body.sprite;
        Bounds bounds = body.bounds;
        Vector2 feet = new Vector2(bounds.center.x, bounds.min.y + bounds.size.y * 0.08f);

        if (sprite == null || !body.enabled
            || !LightSource.Sample(feet, out Vector2 direction, out float length, out float dark))
        {
            Hide();
            return;
        }

        Vector2 tip = direction * (bounds.size.y * heightScale * length);
        (Vector2 feet, Vector2 tip, float width, float dark, Sprite sprite, bool flip) now =
            (feet, tip, bounds.size.x, dark, sprite, body.flipX);
        if (built && (now.feet - last.feet).sqrMagnitude < 0.0004f && (now.tip - last.tip).sqrMagnitude < 0.0025f
            && Mathf.Abs(now.dark - last.dark) < 0.02f && now.width == last.width
            && now.sprite == last.sprite && now.flip == last.flip)
        {
            view.enabled = true;
            return;
        }

        Build(settings, sprite, feet, direction, tip, bounds.size.x, dark);
        last = now;
        built = true;
        view.enabled = true;
    }

    private void Build(Shadow_Settings settings, Sprite sprite, Vector2 feet, Vector2 direction,
        Vector2 tip, float width, float dark)
    {
        if (view == null) CreateView(settings.SortingOrder);

        Vector2 side = new Vector2(direction.y, -direction.x);
        if (side.x < 0f) side = -side;
        side *= width * 0.5f;

        vertices[0] = -side;
        vertices[1] = tip - side * settings.TipWidth;
        vertices[2] = tip + side * settings.TipWidth;
        vertices[3] = side;

        Rect r = sprite.textureRect;
        Texture texture = sprite.texture;
        float left = r.xMin / texture.width, right = r.xMax / texture.width;
        float bottom = r.yMin / texture.height, top = r.yMax / texture.height;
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

    private void CreateView(int sortingOrder)
    {
        // Not a child, so the object's rotation and scale don't affect the shadow.
        var shadow = new GameObject("Shadow", typeof(MeshFilter), typeof(MeshRenderer));
        shadow.transform.SetParent(WorldManager.Existing.transform, true);
        mesh = new Mesh { name = "Shadow" };
        mesh.MarkDynamic();
        shadow.GetComponent<MeshFilter>().sharedMesh = mesh;
        view = shadow.GetComponent<MeshRenderer>();
        view.sortingOrder = sortingOrder;
    }
}