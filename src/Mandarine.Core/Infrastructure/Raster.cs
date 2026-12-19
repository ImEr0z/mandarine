using ImageMagick;
using Mandarine.Core.Converters;

namespace Mandarine.Core;

/// <summary>
/// Images and PDF pages as PNG bytes, for Windows features that take a bitmap (text recognition,
/// clipboard, wallpaper). Images go through the hardened ImageMagick setup like every conversion.
/// </summary>
public static class Raster
{
    public static byte[] ImageToPng(string path, uint maxSide)
    {
        using var image = ImageFormats.ReadFirstFrame(path);
        if (image.Width > maxSide || image.Height > maxSide)
        {
            image.Resize(new MagickGeometry(maxSide, maxSide));
        }

        return image.ToByteArray(MagickFormat.Png);
    }

    /// <summary>A photo of a sheet of paper, cleaned: straightened, borders trimmed, paper whitened. PNG bytes.</summary>
    public static byte[] CleanScan(string path, uint maxSide)
    {
        using var image = Converters.ImageFormats.ReadFirstFrame(path);
        image.AutoOrient();
        if (Math.Max(image.Width, image.Height) > maxSide)
        {
            image.Resize(new ImageMagick.MagickGeometry(maxSide, maxSide) { Greater = true });
        }

        image.Deskew(new ImageMagick.Percentage(40));
        image.ResetPage();
        image.ColorFuzz = new ImageMagick.Percentage(12);
        image.Trim();
        image.ResetPage();
        // Paper to white, ink kept: stretch the levels, then a little sharpening for the OCR.
        image.ContrastStretch(new ImageMagick.Percentage(1), new ImageMagick.Percentage(12));
        image.Sharpen(0, 1);
        return image.ToByteArray(ImageMagick.MagickFormat.Png);
    }

    public static (int Width, int Height) ImageSize(byte[] png)
    {
        using var image = new ImageMagick.MagickImage(png);
        return ((int)image.Width, (int)image.Height);
    }

    public static IEnumerable<byte[]> PdfPagesToPng(string path, int dpi)
    {
        var bytes = File.ReadAllBytes(path);
        var options = new PDFtoImage.RenderOptions(Dpi: dpi, BackgroundColor: SkiaSharp.SKColors.White);
        var pages = PDFtoImage.Conversion.GetPageCount(bytes);
        for (var page = 0; page < pages; page++)
        {
            using var stream = new MemoryStream();
            PDFtoImage.Conversion.SavePng(stream, bytes, page, options: options);
            yield return stream.ToArray();
        }
    }

    // Rendered pages, newest last: zooming back, turning back a page or opening the same file again costs nothing.
    // Keyed by file, its last write time and size (an edited file is a new entry), page and resolution.
    private const long CacheBudget = 96L * 1024 * 1024;
    private static readonly object CacheGate = new();
    private static readonly List<((string Path, long Stamp, long Length, int Page, int Dpi) Key, byte[] Png)> Cache = [];

    public static byte[] PdfPageToPng(string path, int page, int dpi)
    {
        var info = new FileInfo(path);
        var key = (info.FullName, info.LastWriteTimeUtc.Ticks, info.Length, page, dpi);
        lock (CacheGate)
        {
            var hit = Cache.FindIndex(e => e.Key == key);
            if (hit >= 0)
            {
                var entry = Cache[hit];
                Cache.RemoveAt(hit);
                Cache.Add(entry); // most recently used goes last
                return entry.Png;
            }
        }

        using var stream = new MemoryStream();
        var options = new PDFtoImage.RenderOptions(Dpi: dpi, WithAnnotations: true, WithFormFill: true,
            BackgroundColor: SkiaSharp.SKColors.White);
        PDFtoImage.Conversion.SavePng(stream, File.ReadAllBytes(path), page, options: options);
        var png = stream.ToArray();
        lock (CacheGate)
        {
            Cache.Add((key, png));
            while (Cache.Count > 1 && Cache.Sum(e => (long)e.Png.Length) > CacheBudget)
            {
                Cache.RemoveAt(0);
            }
        }

        return png;
    }

    /// <summary>Frees the rendered pages (memory pressure, idle).</summary>
    public static void ClearPageCache()
    {
        lock (CacheGate)
        {
            Cache.Clear();
        }
    }

    public static bool IsImage(string path) => FileKinds.Detect(path) == FileKind.Image;

    public static bool IsPdf(string path) => FileKinds.Detect(path) == FileKind.Pdf;
}
