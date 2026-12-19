using System.Security.Cryptography;
using Mandarine.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using OcrLine = Mandarine.Core.OcrLine;
using OcrWord = Mandarine.Core.Converters.OcrWord; // Windows.Media.Ocr has the same names

namespace Mandarine.App.Services;

/// <summary>Windows OCR on a picture, remembered by the picture's content: reading the same page again (Détecter twice, the editor then the mask) is free.</summary>
internal static class OcrCache
{
    private const int Capacity = 12;
    private static readonly object Gate = new();
    private static readonly List<(string Hash, IReadOnlyList<OcrLine> Lines, int Width, int Height)> Entries = [];

    /// <summary>The lines read (words in pixels), or null when no OCR language is installed.</summary>
    public static async Task<(IReadOnlyList<OcrLine> Lines, int Width, int Height)?> ReadAsync(byte[] png)
    {
        var hash = Convert.ToHexString(SHA1.HashData(png));
        lock (Gate)
        {
            var hit = Entries.FindIndex(e => e.Hash == hash);
            if (hit >= 0)
            {
                var entry = Entries[hit];
                Entries.RemoveAt(hit);
                Entries.Add(entry);
                return (entry.Lines, entry.Width, entry.Height);
            }
        }

        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
        {
            return null;
        }

        using var stream = new MemoryStream(png).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var recognized = await engine.RecognizeAsync(bitmap);
        IReadOnlyList<OcrLine> lines = recognized.Lines
            .Select(l => new OcrLine(l.Words.Select(w => new OcrWord(w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height)).ToList()))
            .ToList();
        lock (Gate)
        {
            Entries.Add((hash, lines, bitmap.PixelWidth, bitmap.PixelHeight));
            if (Entries.Count > Capacity)
            {
                Entries.RemoveAt(0);
            }
        }

        return (lines, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
        }
    }
}
