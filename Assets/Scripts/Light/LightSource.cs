using System;
using System.Collections.Generic;
using UnityEngine;

public enum LightMode { Global, Area }

[Serializable]
public class Sun_Settings
{
    [Tooltip("Direction shadows fall, in degrees. 0 = right, 90 = up.")]
    public float ShadowAngle = 315f;
    [Tooltip("Height of the sun. Low = long shadows.")]
    [Range(5f, 90f)] public float Elevation = 40f;
    [Range(0f, 1f)] public float Darkness = 0.45f;
    [Tooltip("Degrees per second the shadows turn. 0 = still.")]
    public float TurnSpeed;
}

[Serializable]
public class AreaLight_Settings
{
    [Min(0.5f)] public float Radius = 8f;
    [Tooltip("Height above the ground. Low = long shadows.")]
    [Min(0.1f)] public float Height = 2f;
    [Range(0f, 1f)] public float Darkness = 0.7f;
}

public class LightSource : MonoBehaviour, ITick
{
    private const float MaxLength = 3f; // in caster heights

    [SerializeField] private LightMode mode = LightMode.Area;
    [SerializeField] private Sun_Settings sun = new Sun_Settings();
    [SerializeField] private AreaLight_Settings area = new AreaLight_Settings();

    public static LightSource Sun { get; private set; }
    private static readonly List<LightSource> areas = new List<LightSource>();

    public LightMode Mode => mode;
    public Vector2 Position { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Sun = null;
        areas.Clear();
    }

    private void OnEnable()
    {
        Position = transform.position;
        if (mode == LightMode.Global)
        {
            if (Sun != null && Sun != this)
            {
                Debug.LogWarning("Only one global light is allowed. Extra one removed.", this);
                Destroy(this);
                return;
            }
            Sun = this;
        }
        else areas.Add(this);

        _ = WorldManager.Instance; // makes sure shadows get processed
        TickManager.AddTick(this);
    }

    private void OnDisable()
    {
        TickManager.RemoveTick(this);
        areas.Remove(this);
        if (Sun == this) Sun = null;
    }

    public void Tick(float dt)
    {
        Position = transform.position;
        if (mode == LightMode.Global && sun.TurnSpeed != 0f)
            sun.ShadowAngle = Mathf.Repeat(sun.ShadowAngle + sun.TurnSpeed * dt, 360f);
    }

    #region Movement
    public void MoveTo(Vector2 point)
    {
        transform.position = new Vector3(point.x, point.y, transform.position.z);
        Position = point;
    }

    public void Move(Vector2 delta) => MoveTo((Vector2)transform.position + delta);

    // For the sun: moving across the sky.
    public void SetSunAngle(float shadowAngle, float elevation)
    {
        sun.ShadowAngle = Mathf.Repeat(shadowAngle, 360f);
        sun.Elevation = Mathf.Clamp(elevation, 5f, 90f);
    }
    #endregion

    // The strongest light wins. False = no shadow here.
    public static bool Sample(Vector2 point, out Vector2 direction, out float length, out float darkness)
    {
        direction = Vector2.down;
        length = darkness = 0f;

        if (Sun != null)
        {
            direction = GFunctions.DirectionOf(Sun.sun.ShadowAngle);
            length = Mathf.Min(MaxLength, 1f / Mathf.Tan(Sun.sun.Elevation * Mathf.Deg2Rad));
            darkness = Sun.sun.Darkness;
        }

        foreach (LightSource light in areas)
        {
            Vector2 offset = point - light.Position;
            float sqr = offset.sqrMagnitude, radius = light.area.Radius;
            if (sqr >= radius * radius || sqr < 0.04f) continue;

            float distance = Mathf.Sqrt(sqr);
            float strength = light.area.Darkness * (1f - distance / radius);
            if (strength <= darkness) continue;

            darkness = strength;
            direction = offset / distance; // away from the light
            length = Mathf.Min(MaxLength, distance / light.area.Height);
        }
        return darkness > 0.02f && length > 0.01f;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        if (mode == LightMode.Area) Gizmos.DrawWireSphere(transform.position, area.Radius);
        else Gizmos.DrawRay(transform.position, (Vector3)GFunctions.DirectionOf(sun.ShadowAngle) * 3f);
    }
}