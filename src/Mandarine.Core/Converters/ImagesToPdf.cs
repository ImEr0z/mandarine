using ImageMagick;
using Mandarine.Core.Actions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Mandarine.Core.Converters;

/// <summary>Page size, orientation and margin typed by the user for pictures turned into a PDF ("A4 paysage 10").</summary>
public sealed record PageSetup(string Size, string Orientation, double MarginMillimetres)
{
    public static readonly PageSetup Default = new("a4", "auto", 10);

    /// <summary>Words in any order; what is not said keeps its usual value (A4, orientation of each picture, 10 mm).</summary>
    public static PageSetup Parse(string? text)
    {
        var setup = Default;
        foreach (var word in (text ?? string.Empty).Split([' ', ',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var w = word.ToLowerInvariant().TrimEnd('m').TrimEnd('m');
            switch (w)
            {
                case "a3" or "a4" or "a5" or "lettre" or "letter" or "auto" or "image":
                    setup = setup with { Size = w == "letter" ? "lettre" : w };
                    break;
                case "portrait" or "vertical":
                    setup = setup with { Orientation = "portrait" };
                    break;
                case "paysage" or "landscape" or "horizontal":
                    setup = setup with { Orientation = "paysage" };
                    break;
                default:
                    if (double.TryParse(w.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var margin) && margin is >= 0 and <= 60)
                    {
                        setup = setup with { MarginMillimetres = margin };
                    }
                    else
                    {
                        throw new InvalidOperationException($"« {word} » n'est pas compris. Exemple : A4 paysage 10 (page, orientation, marge en mm).");
                    }

                    break;
            }
        }

        return setup;
    }

    /// <summary>Page size in points for a picture of the given shape.</summary>
    public (double Width, double Height) PageFor(double pictureWidth, double pictureHeight)
    {
        var (width, height) = Size switch
        {
            "a3" => (841.89, 1190.55),
            "a5" => (419.53, 595.28),
            "lettre" => (612.0, 792.0),
            "auto" or "image" => (pictureWidth * 72 / 150 + 2 * MarginMillimetres * 72 / 25.4, pictureHeight * 72 / 150 + 2 * MarginMillimetres * 72 / 25.4),
            _ => (595.28, 841.89),
        };
        if (Size is "auto" or "image")
        {
            return (width, height);
        }

        var landscape = Orientation == "paysage" || (Orientation == "auto" && pictureWidth > pictureHeight);
        return landscape ? (Math.Max(width, height), Math.Min(width, height)) : (Math.Min(width, height), Math.Max(width, height));
    }
}

/// <summary>Pictures into one PDF, a page each, with the page size, orientation and margin the user asks for.</summary>
internal sealed class ImagesToPdfAction : FileAction
{
    public override string Id => "image.to.pdf.setup";

    public override string Title => "Images en PDF (réglages)";

    public override string Glyph => "";

    public override ActionGroup Group => ActionGroup.Tools;

    public override bool Accepts(string path) => ImageFormats.IsImage(path);

    public override ActionPrompt Prompt { get; } = new("Page, orientation, marge",
        "Exemples : A4 paysage 10 · Lettre portrait 5 · auto 0 (page à la taille de l'image). Vide : A4, selon l'image, marge 10 mm. Plusieurs images : une page chacune, dans l'ordre des noms.");

    public override Task<ActionResult> RunAsync(
        IReadOnlyList<string> inputs, ActionContext context, IProgress<ActionProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var setup = PageSetup.Parse(context.Input);
            var ordered = inputs.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            var output = OutputPaths.ForFile(ordered[0], "pdf", context.OutputDirectory, ordered.Count > 1 ? $"{ordered.Count} images" : "réglé");
            try
            {
                PdfTools.InitFonts();
                using var document = new PdfDocument();
                for (var i = 0; i < ordered.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new ActionProgress(i, ordered.Count, ordered[i], null));
                    byte[] jpeg;
                    uint pixelWidth, pixelHeight;
                    using (var image = ImageFormats.ReadFirstFrame(ordered[i]))
                    {
                        image.AutoOrient();
                        if (image.HasAlpha)
                        {
                            image.BackgroundColor = MagickColors.White;
                            image.Alpha(AlphaAction.Remove);
                        }

                        image.Quality = 90;
                        jpeg = image.ToByteArray(MagickFormat.Jpeg);
                        (pixelWidth, pixelHeight) = (image.Width, image.Height);
                    }

                    var (pageWidth, pageHeight) = setup.PageFor(pixelWidth, pixelHeight);
                    var page = document.AddPage();
                    page.Width = XUnit.FromPoint(pageWidth);
                    page.Height = XUnit.FromPoint(pageHeight);
                    var margin = setup.MarginMillimetres * 72 / 25.4;
                    double boxWidth = pageWidth - 2 * margin, boxHeight = pageHeight - 2 * margin;
                    var scale = Math.Min(boxWidth / pixelWidth, boxHeight / pixelHeight);
                    double drawWidth = pixelWidth * scale, drawHeight = pixelHeight * scale;
                    using var stream = new MemoryStream(jpeg);
                    using var picture = XImage.FromStream(stream);
                    using var graphics = XGraphics.FromPdfPage(page);
                    graphics.DrawImage(picture, (pageWidth - drawWidth) / 2, (pageHeight - drawHeight) / 2, drawWidth, drawHeight);
                }

                document.Save(output);
                PdfMetadata.Scrub(output);
            }
            catch
            {
                OutputPaths.Discard(output);
                throw;
            }

            return new ActionResult([output], []);
        }, cancellationToken);
}
