using ImageMagick;
using ImageMagick.Drawing;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Mandarine.Core.Converters;
using PdfSharp.Pdf.IO;

namespace Mandarine.Core;

/// <summary>A black box (or, with <paramref name="Blur"/>, a pixelated zone) on a page. X, Y, Width and Height are fractions (0 to 1) of the page, measured from its top-left corner.</summary>
public sealed record PdfRedaction(int Page, double X, double Y, double Width, double Height, bool Blur = false);

/// <summary>
/// Redaction that really removes what is under the boxes. A page with boxes is drawn to an image, the boxes are painted
/// on the image, and the page is rebuilt from that image: no text, no hidden layer, nothing left to copy or recover
/// from the pixels that were covered. Pages without a box are copied untouched (their text stays selectable).
/// </summary>
public static class PdfRedactor
{
    public const int Dpi = 200;

    /// <summary>
    /// Writes the redacted copy to <paramref name="output"/> and returns how many pages were turned into images.
    /// With <paramref name="recognize"/> (OCR of a PNG), those pages get an invisible text layer read from the redacted picture,
    /// so the text that remains can still be selected and edited; what was covered is not in it.
    /// </summary>
    public static int Save(string input, string output, IReadOnlyList<PdfRedaction> marks, Func<byte[], IReadOnlyList<OcrWord>>? recognize = null)
    {
        var byPage = marks.GroupBy(m => m.Page).ToDictionary(g => g.Key, g => g.ToList());
        using var source = PdfReader.Open(input, PdfDocumentOpenMode.Import);
        using var result = new PdfDocument();
        for (var i = 0; i < source.PageCount; i++)
        {
            if (!byPage.TryGetValue(i, out var boxes))
            {
                result.AddPage(source.Pages[i]);
                continue;
            }

            using var image = new MagickImage(Raster.PdfPageToPng(input, i, Dpi));
            // Not ColorAlpha: it builds an "xc:" canvas, a coder the hardened ImageMagick policy refuses.
            // The page is already drawn on white, so dropping the alpha channel is enough.
            image.HasAlpha = false;
            foreach (var box in boxes)
            {
                var left = Math.Clamp(box.X, 0, 1) * image.Width;
                var top = Math.Clamp(box.Y, 0, 1) * image.Height;
                var right = Math.Clamp(box.X + box.Width, 0, 1) * image.Width;
                var bottom = Math.Clamp(box.Y + box.Height, 0, 1) * image.Height;
                if (box.Blur)
                {
                    Pixelate(image, left, top, right, bottom);
                }
                else
                {
                    image.Draw(new DrawableFillColor(MagickColors.Black), new DrawableRectangle(left, top, right, bottom));
                }
            }

            var words = recognize?.Invoke(image.ToByteArray(MagickFormat.Png));
            // JPEG: the format PDFsharp embeds reliably (the merge fallback does the same).
            image.Quality = 92;
            using var stream = new MemoryStream(image.ToByteArray(MagickFormat.Jpeg));
            var page = result.AddPage();
            page.Width = XUnit.FromPoint(image.Width * 72.0 / Dpi);
            page.Height = XUnit.FromPoint(image.Height * 72.0 / Dpi);
            using var graphics = XGraphics.FromPdfPage(page);
            using var xImage = XImage.FromStream(stream);
            graphics.DrawImage(xImage, 0, 0, page.Width.Point, page.Height.Point);
            if (words is not null)
            {
                SearchablePdf.DrawHiddenText(graphics, words, Dpi);
            }
        }

        result.Save(output);
        PdfMetadata.Scrub(output);
        return byPage.Count;
    }

    /// <summary>Side of a block for a zone of this size in pixels: a third of its short side, so a line of text is a few blocks high.</summary>
    public static double BlockSize(double width, double height) => Math.Max(6, Math.Min(width, height) / 3);

    /// <summary>Redraws the zone as large blocks: unreadable, and no blur to undo.</summary>
    private static void Pixelate(MagickImage image, double left, double top, double right, double bottom)
    {
        var x = (int)Math.Clamp(left, 0, image.Width - 1);
        var y = (int)Math.Clamp(top, 0, image.Height - 1);
        var width = (uint)Math.Clamp(right - x, 1, image.Width - x);
        var height = (uint)Math.Clamp(bottom - y, 1, image.Height - y);
        var block = BlockSize(width, height);
        using var piece = (MagickImage)image.Clone();
        piece.Crop(new MagickGeometry(x, y, width, height));
        piece.ResetPage();
        piece.Scale(new MagickGeometry((uint)Math.Max(1, width / block), (uint)Math.Max(1, height / block)) { IgnoreAspectRatio = true });
        piece.Sample(new MagickGeometry(width, height) { IgnoreAspectRatio = true });
        image.Composite(piece, x, y, CompositeOperator.Over);
    }
}
