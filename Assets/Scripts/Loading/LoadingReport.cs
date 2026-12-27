using UnityEngine;

// Static access to the loading screen from any script. The handler is created on first use.
// Adding this component in a scene just creates the handler early.
public class LoadingReport : MonoBehaviour
{
    public static bool IsLoading => Handler != null && Handler.IsLoading;
    public static float Progress => Handler != null ? Handler.Progress : 0f;
    public static int CurrentStep => Handler != null ? Handler.CurrentStep : 0;
    public static int TotalStep => Handler != null ? Handler.TotalStep : 0;

    private static LoadingHandler Handler => LoadingHandler.Instance;

    private void Awake() => Ensure();

    public static LoadingHandler Ensure() =>
        Handler != null ? Handler : new GameObject(nameof(LoadingHandler)).AddComponent<LoadingHandler>();

    public static bool LoadingScene(string sceneName, string loadingText = "Asset", int expectedSteps = 0) =>
        Ensure().Load(sceneName, loadingText, expectedSteps);

    public static bool LoadingScene(int buildIndex, string loadingText = "Asset", int expectedSteps = 0) =>
        Ensure().Load(buildIndex, loadingText, expectedSteps);

    // Declares work in the current scene: joins a running load, or opens the loading screen.
    public static void Begin(string loadingText, int steps)
    {
        LoadingHandler handler = Ensure();
        if (handler.IsLoading) handler.AddStep(steps);
        else handler.Show(loadingText, steps);
    }

    // These do nothing when there is no handler, so a scene also runs on its own in the editor.
    public static void AddStep(int count = 1)
    {
        if (Handler != null) Handler.AddStep(count);
    }

    public static void ReportStep(string loadingText = null, int count = 1)
    {
        if (Handler != null) Handler.ReportStep(loadingText, count);
    }
}