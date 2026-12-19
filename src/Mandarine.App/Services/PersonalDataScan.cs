using System.Windows;
using Mandarine.Core;
using OcrLine = Mandarine.Core.OcrLine;
using OcrWord = Mandarine.Core.Converters.OcrWord; // Windows.Media.Ocr has the same names

namespace Mandarine.App.Services;

/// <summary>Reads a picture with the OCR built into Windows and returns the personal data it finds, as fractions (0 to 1) of the picture.</summary>
internal static class PersonalDataScan
{
    public static async Task<IReadOnlyList<Rect>> FindAsync(byte[] png, PersonalKind kinds = PersonalKind.All)
    {
        var read = await OcrCache.ReadAsync(png)
            ?? throw new InvalidOperationException("Aucune langue de reconnaissance de texte n'est installée dans Windows "
                + "(Paramètres > Heure et langue > Langue > Options de la langue).");
        double width = read.Width, height = read.Height;
        return PersonalData.Find(read.Lines, kinds)
            .Select(z => Clamp(new Rect(z.X / width, z.Y / height, z.Width / width, z.Height / height)))
            .ToList();
    }

    /// <summary>The words Windows OCR reads on a picture, in pixels; empty when no OCR language is installed. Blocks: call from a worker thread.</summary>
    public static IReadOnlyList<OcrWord> Words(byte[] png) =>
        OcrCache.ReadAsync(png).GetAwaiter().GetResult() is { } read ? read.Lines.SelectMany(l => l.Words).ToList() : [];

    private static Rect Clamp(Rect r)
    {
        var x = Math.Clamp(r.X, 0, 1);
        var y = Math.Clamp(r.Y, 0, 1);
        return new Rect(x, y, Math.Clamp(r.Right, 0, 1) - x, Math.Clamp(r.Bottom, 0, 1) - y);
    }
}
