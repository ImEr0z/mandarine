namespace Mandarine.App.Services;

/// <summary>Tells the installed Mandarine from a test build (run.ps1, publish\Mandarine.exe), so the name on screen shows which one is running.</summary>
internal static class AppInfo
{
    public static bool IsTest { get; } = !AppUpdater.IsInstalled;

    public static string Name => IsTest ? "Mandarine test" : "Mandarine";

    /// <summary>Marks a title shown to the user when this is the test build.</summary>
    public static string Mark(string title) => IsTest && !title.Contains("test", StringComparison.OrdinalIgnoreCase) ? $"{title} [TEST]" : title;

    /// <summary>Windows names a notification after the app's identity, and kept "Mandarine test" for the installed one: give each build its own identity and name. The installed one keeps the id Velopack stamps on its shortcuts.</summary>
    public static void RegisterIdentity()
    {
        var id = IsTest ? "Mandarine.Test" : "velopack.MandarineApp";
        SetCurrentProcessExplicitAppUserModelID(id);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{id}");
            key.SetValue("DisplayName", Name);
        }
        catch (Exception)
        {
            // The name is cosmetic: never stop the app for it.
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
