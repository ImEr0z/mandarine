using System.Windows;
using System.Windows.Media.Imaging;

namespace Mandarine.App.Services;

/// <summary>What the clipboard holds as files: copied files, or a picture (a screenshot) saved as a PNG so that the panel can work on it.</summary>
internal static class ClipboardFiles
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    /// <summary>Changes each time the clipboard content changes.</summary>
    public static uint Sequence => GetClipboardSequenceNumber();

    /// <summary>Call on the UI thread. Empty when the clipboard holds neither.</summary>
    public static IReadOnlyList<string> Read()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
                if (files.Count > 0)
                {
                    return files;
                }
            }

            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image)
            {
                var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Mandarine");
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, $"Presse-papiers {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var stream = File.Create(path);
                encoder.Save(stream);
                return [path];
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex); // another program holds the clipboard
        }

        return [];
    }
}
