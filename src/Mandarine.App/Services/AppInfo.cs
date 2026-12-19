namespace Mandarine.App.Services;

/// <summary>Tells the installed Mandarine from a test build (run.ps1, publish\Mandarine.exe), so the name on screen shows which one is running.</summary>
internal static class AppInfo
{
    public static bool IsTest { get; } = !AppUpdater.IsInstalled;

    public static string Name => IsTest ? "Mandarine test" : "Mandarine";

    /// <summary>Marks a title shown to the user when this is the test build.</summary>
    public static string Mark(string title) => IsTest && !title.Contains("test", StringComparison.OrdinalIgnoreCase) ? $"{title} [TEST]" : title;
}
