using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mandarine.Core;

namespace Mandarine.App.Services;

/// <summary>Reads the text of a scanned page with the OCR of Windows, as lines that the text editor can change, with the real ink color.</summary>
internal static class ScanText
{
    private const int Dpi = 200;

    /// <summary>Blocks: call from a worker thread. Empty when no OCR language is installed.</summary>
    public static IReadOnlyList<PdfTextLine> Read(string path, int page, double pageHeight)
    {
        var png = Raster.PdfPageToPng(path, page, Dpi);
        var words = PersonalDataScan.Words(png);
        var decoded = new BitmapImage();
        using (var stream = new MemoryStream(png))
        {
            decoded.BeginInit();
            decoded.CacheOption = BitmapCacheOption.OnLoad;
            decoded.StreamSource = stream;
            decoded.EndInit();
        }

        var bitmap = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);
        var width = bitmap.PixelWidth;
        var height = bitmap.PixelHeight;
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);

        int InkColor(double left, double top, double boxWidth, double boxHeight)
        {
            var x0 = Math.Clamp((int)left, 0, width - 1);
            var y0 = Math.Clamp((int)top, 0, height - 1);
            var x1 = Math.Clamp((int)(left + boxWidth), x0 + 1, width);
            var y1 = Math.Clamp((int)(top + boxHeight), y0 + 1, height);
            var samples = new List<(int Light, int Color)>();
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    var i = (y * width + x) * 4;
                    int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                    samples.Add((r + g + b, (r << 16) | (g << 8) | b));
                }
            }

            // The darkest tenth of the pixels is the ink, whatever the paper is.
            var ink = samples.OrderBy(s => s.Light).Take(Math.Max(1, samples.Count / 10)).ToList();
            int R = (int)ink.Average(s => (s.Color >> 16) & 255), G = (int)ink.Average(s => (s.Color >> 8) & 255), B = (int)ink.Average(s => s.Color & 255);
            return (R << 16) | (G << 8) | B;
        }

        return PdfEditor.LinesFromWords(page, words, Dpi, pageHeight, InkColor);
    }
}
