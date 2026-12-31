using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

// Runs the world workflow (Grid, Terrain, then Nature) and reports it to the loading screen.
public class WorldManager : MonoBehaviour
{
    [SerializeField] private bool generateOnStart = true;
    [SerializeField] private bool generateGrid = true;
    [SerializeField] private bool generateTerrain = true;
    [SerializeField] private bool generateNature = true;

    public event Action Generated;
    public bool IsGenerating { get; private set; }
    public bool IsReady { get; private set; }
    public GridGenerator Grid { get; private set; }
    public TerrainGenerator Terrain { get; private set; }
    public NatureGenerator Nature { get; private set; }

    private CancellationTokenSource cancel;
    private int declared, reported; // loading steps of the current run

    private void Awake()
    {
        if (!TryGetComponent<LoadingReport>(out _)) gameObject.AddComponent<LoadingReport>();
        EnsureChildren();
        // Declared in Awake, so a running scene load sees the steps before it can close.
        if (generateOnStart) Declare();
    }

    private async void Start()
    {
        if (generateOnStart) await RunAsync();
    }

    private void OnDestroy() => cancel?.Cancel();

    [ContextMenu("Generate")]
    private async void GenerateFromMenu() => await GenerateAsync();

    // Call from the main thread. A new call cancels the running one.
    public Task<bool> GenerateAsync()
    {
        cancel?.Cancel();
        CompleteSteps(); // close out the cancelled run
        EnsureChildren();
        Declare();
        return RunAsync();
    }

    private void Declare()
    {
        if (!Application.isPlaying) return;
        // Only enabled generators add steps. All counts depend on the map size.
        int width = Grid != null ? Grid.TargetWidth : 0;
        int height = Grid != null ? Grid.TargetHeight : 0;
        declared = 0;
        if (generateGrid) declared += GridGenerator.StepCount(width, height);
        if (generateTerrain) declared += TerrainGenerator.StepCount(width, height);
        if (generateNature) declared += NatureGenerator.StepCount(width, height);
        reported = 0;
        LoadingReport.Begin("World", declared);
    }

    private async Task<bool> RunAsync()
    {
        var source = cancel = new CancellationTokenSource();
        CancellationToken token = source.Token;
        IsGenerating = true;
        IsReady = false;

        try
        {
            if (generateGrid)
            {
                Nature.Clear(); // old objects don't belong on the new map
                if (!await Grid.GenerateAsync(() => Report("Grid", token), token)) return false;
            }
            if (generateTerrain && !await Terrain.GenerateAsync(Grid, () => Report("Terrain", token), token)) return false;
            if (generateNature && !await Nature.GenerateAsync(Grid, () => Report("Nature", token), token)) return false;

            IsReady = true;
            Generated?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            return false;
        }
        finally
        {
            // A newer run owns the counters. A destroyed world must not touch the next scene's load.
            if (cancel == source && this != null)
            {
                cancel = null;
                IsGenerating = false;
                CompleteSteps(); // a failed run must not leave the screen stuck
            }
            source.Dispose();
        }
    }

    private void Report(string label, CancellationToken token)
    {
        if (token.IsCancellationRequested || reported >= declared) return;
        reported++;
        LoadingReport.ReportStep(label);
    }

    private void CompleteSteps()
    {
        if (reported < declared) LoadingReport.ReportStep(null, declared - reported);
        reported = declared = 0;
    }

    // Generators are children of World. Found, moved or created as needed.
    private void EnsureChildren()
    {
        Grid = EnsureChild(Grid, "GridGenerator");
        Terrain = EnsureChild(Terrain, "TerrainGenerator");
        Nature = EnsureChild(Nature, "NatureGenerator");
    }

    private T EnsureChild<T>(T current, string label) where T : Component
    {
        if (current == null) current = GetComponentInChildren<T>();
        if (current == null)
        {
            var child = new GameObject(label);
            child.transform.SetParent(transform, false);
            return child.AddComponent<T>();
        }
        // An existing object nested deeper (Terrain under Grid) moves up to World.
        if (current.transform != transform && current.transform.parent != transform)
            current.transform.SetParent(transform, true);
        return current;
    }
}