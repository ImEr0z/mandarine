using System.Windows;
using Mandarine.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using OcrLine = Mandarine.Core.OcrLine;
using OcrWord = Mandarine.Core.Converters.OcrWord; // Windows.Media.Ocr has the same names

namespace Mandarine.App.Services;

/// <summary>Reads a picture with the OCR built into Windows and returns the personal data it finds, as fractions (0 to 1) of the picture.</summary>
internal static class PersonalDataScan
{
    public static async Task<IReadOnlyList<Rect>> FindAsync(byte[] png, PersonalKind kinds = PersonalKind.All)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Aucune langue de reconnaissance de texte n'est installée dans Windows "
                + "(Paramètres > Heure et langue > Langue > Options de la langue).");

        using var stream = new MemoryStream(png).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var recognized = await engine.RecognizeAsync(bitmap);
        var lines = recognized.Lines
            .Select(l => new OcrLine(l.Words.Select(w => new OcrWord(w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height)).ToList()))
            .ToList();
        double width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        return PersonalData.Find(lines, kinds)
            .Select(z => Clamp(new Rect(z.X / width, z.Y / height, z.Width / width, z.Height / height)))
            .ToList();
    }

    /// <summary>The words Windows OCR reads on a picture, in pixels; empty when no OCR language is installed. Blocks: call from a worker thread.</summary>
    public static IReadOnlyList<OcrWord> Words(byte[] png)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
        {
            return [];
        }

        using var stream = new MemoryStream(png).AsRandomAccessStream();
        var decoder = BitmapDecoder.CreateAsync(stream).AsTask().GetAwaiter().GetResult();
        using var bitmap = decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask().GetAwaiter().GetResult();
        var recognized = engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();
        return recognized.Lines.SelectMany(l => l.Words)
            .Select(w => new OcrWord(w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height))
            .ToList();
    }

    private static Rect Clamp(Rect r)
    {
        var x = Math.Clamp(r.X, 0, 1);
        var y = Math.Clamp(r.Y, 0, 1);
        return new Rect(x, y, Math.Clamp(r.Right, 0, 1) - x, Math.Clamp(r.Bottom, 0, 1) - y);
    }
}
