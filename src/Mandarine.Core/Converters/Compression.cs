using ImageMagick;
using Mandarine.Core.Actions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace Mandarine.Core.Converters;

/// <summary>Makes a PDF lighter by re-encoding its JPEG pictures (what a scan or a photo PDF is made of); text and vector pages are untouched.</summary>
internal static class PdfCompressor
{
    /// <summary>From gentle to strong: how much the pictures shrink (scale) and how hard they are compressed (JPEG quality).</summary>
    public static readonly (double Scale, int Quality)[] Ladder = [(1, 85), (1, 72), (0.8, 65), (0.65, 55), (0.5, 45), (0.4, 38)];

    public static void Recompress(string input, string output, (double Scale, int Quality) level)
    {
        MagickSecurity.EnsureApplied();
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        var done = new HashSet<PdfObject>();
        foreach (var page in document.Pages)
        {
            if (page.Resources?.Elements.GetDictionary("/XObject") is not { } xobjects)
            {
                continue;
            }

            foreach (var item in xobjects.Elements.Values)
            {
                if ((item as PdfReference)?.Value is PdfDictionary { Stream: { } } picture && done.Add(picture))
                {
                    Shrink(picture, level);
                }
            }
        }

        document.Save(output);
        PdfMetadata.Scrub(output);
    }

    private static void Shrink(PdfDictionary picture, (double Scale, int Quality) level)
    {
        if (picture.Elements.GetName("/Subtype") != "/Image" || picture.Elements.GetName("/Filter") != "/DCTDecode"
            || picture.Elements.ContainsKey("/Decode") || picture.Elements.GetName("/ColorSpace") == "/DeviceCMYK")
        {
            return; // only plain JPEG pictures: anything else is left as it is
        }

        try
        {
            using var image = new MagickImage(picture.Stream.UnfilteredValue);
            if (image.ColorSpace == ColorSpace.CMYK)
            {
                return;
            }

            if (level.Scale < 1)
            {
                image.Resize(new Percentage(level.Scale * 100));
            }

            image.Strip();
            image.Quality = (uint)level.Quality;
            var smaller = image.ToByteArray(MagickFormat.Jpeg);
            if (smaller.Length < picture.Stream.Length)
            {
                picture.Stream.Value = smaller;
                picture.Elements.SetInteger("/Width", (int)image.Width);
                picture.Elements.SetInteger("/Height", (int)image.Height);
            }
        }
        catch (MagickException)
        {
            // A picture ImageMagick cannot read stays as it is.
        }
    }

    /// <summary>The gentlest level that gets the file under <paramref name="targetBytes"/>, or the strongest one. Returns the size.</summary>
    public static long CompressToTarget(string input, string output, long targetBytes)
    {
        var temporary = output + ".try";
        try
        {
            foreach (var level in Ladder)
            {
                Recompress(input, temporary, level);
                if (new FileInfo(temporary).Length <= targetBytes || level == Ladder[^1])
                {
                    File.Move(temporary, output, overwrite: true);
                    return new FileInfo(output).Length;
                }
            }
        }
        finally
        {
            File.Delete(temporary);
        }

        return new FileInfo(output).Length;
    }
}

/// <summary>Shrinks a picture to a file size: quality first, then size, until it fits.</summary>
internal static class ImageCompressor
{
    public static string ToTarget(string input, string output, long targetBytes, string extension, int maxSide)
    {
        var temporary = output + ".try";
        try
        {
            double scale = 1;
            foreach (var quality in new[] { 90, 82, 74, 66, 58, 50, 42, 36, 30 })
            {
                ImageFormats.Transform(input, temporary, extension, image =>
                {
                    ImageToolAction.RemoveMetadata(image);
                    var side = Math.Max(image.Width, image.Height);
                    var limit = Math.Min(maxSide > 0 ? maxSide : int.MaxValue, side * scale);
                    if (limit < side)
                    {
                        image.Resize(new MagickGeometry((uint)limit, (uint)limit));
                    }

                    image.Quality = (uint)quality;
                });
                if (new FileInfo(temporary).Length <= targetBytes)
                {
                    break;
                }

                if (quality <= 58)
                {
                    scale *= 0.85; // quality alone is not enough: the picture itself gets smaller
                }
            }

            File.Move(temporary, output, overwrite: true);
            return output;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

/// <summary>Compress a PDF or a picture to a size the user types (megabytes).</summary>
internal sealed class CompressToSizeAction : PerFileAction
{
    public override string Id => "compress.target";

    public override string Title => "Compresser à une taille";

    public override string Glyph => "";

    public override ActionGroup Group => ActionGroup.Tools;

    private static bool Handles(string path) => Pdf.IsPdf(path) || ImageFormats.IsImage(path);

    public override bool Accepts(string path) => Directory.Exists(path) ? FolderBatch.HasMatching(path, Handles) : Handles(path);

    public override ActionPrompt Prompt { get; } = new("Taille maximale (Mo)", "Exemple : 5. Mandarine réduit la qualité, puis la taille des images, jusqu'à y arriver.");

    protected override Task<string> ProcessAsync(
        string input, ActionContext context, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!double.TryParse((context.Input ?? string.Empty).Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var megabytes) || megabytes < 0.05)
        {
            throw new InvalidOperationException("Entrez une taille en Mo, par exemple 5.");
        }

        var target = (long)(megabytes * 1024 * 1024);
        return Directory.Exists(input)
            ? FolderBatch.RunAsync(input, context, "réduits", Handles,
                (file, inner, token) => Presets.CompressAsync(file, inner, target, "réduite", token), progress, cancellationToken)
            : Presets.CompressAsync(input, context, target, "réduite", cancellationToken);
    }
}

/// <summary>A folder dropped on a size or preset action: every matching file inside goes through it, into a new folder next to the original.</summary>
internal static class FolderBatch
{
    public static bool HasMatching(string folder, Func<string, bool> accepts)
    {
        try
        {
            return Directory.EnumerateFiles(folder).Any(accepts);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static async Task<string> RunAsync(
        string folder, ActionContext context, string suffix, Func<string, bool> accepts,
        Func<string, ActionContext, CancellationToken, Task<string>> one, IProgress<double>? progress, CancellationToken token)
    {
        var files = Directory.EnumerateFiles(folder).Where(accepts).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (files.Count == 0)
        {
            throw new InvalidOperationException("Aucun fichier à traiter dans ce dossier.");
        }

        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) ?? folder;
        var name = $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))} - {suffix}";
        var target = Path.Combine(parent, name);
        for (var n = 2; Directory.Exists(target); n++)
        {
            target = Path.Combine(parent, $"{name} ({n})");
        }

        Directory.CreateDirectory(target);
        var inner = new ActionContext
        {
            Input = context.Input, OutputDirectory = target, Quality = context.Quality, MaxDimension = context.MaxDimension,
            Dpi = context.Dpi, NameSuffix = context.NameSuffix, Tools = context.Tools,
        };
        var failed = new List<string>();
        for (var i = 0; i < files.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await one(files[i], inner, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add($"{Path.GetFileName(files[i])} : {ErrorText.For(ex)}");
            }

            progress?.Report((i + 1.0) / files.Count);
        }

        if (failed.Count == files.Count)
        {
            Directory.Delete(target, recursive: true);
            throw new InvalidOperationException(failed[0]);
        }

        return target;
    }
}

/// <summary>One-click settings for a usual need.</summary>
internal sealed class PresetAction(string id, string title, string glyph, string suffix, Func<string, bool> accepts, Func<string, ActionContext, string, CancellationToken, Task<string>> run) : PerFileAction
{
    public override string Id => id;

    public override string Title => title;

    public override string Glyph => glyph;

    public override ActionGroup Group => ActionGroup.Tools;

    public override bool Accepts(string path) => Directory.Exists(path) ? FolderBatch.HasMatching(path, accepts) : accepts(path);

    protected override Task<string> ProcessAsync(string input, ActionContext context, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Directory.Exists(input)
            ? FolderBatch.RunAsync(input, context, suffix, accepts, (file, inner, token) => run(file, inner, suffix, token), progress, cancellationToken)
            : run(input, context, suffix, cancellationToken);

    public static IEnumerable<FileAction> All()
    {
        yield return new CompressToSizeAction();
        // Mail: under 9 MB (the usual 10 MB limit, with room for the message).
        yield return new PresetAction("preset.mail", "Pour un mail", "", "pour mail",
            p => Pdf.IsPdf(p) || ImageFormats.IsImage(p),
            (input, context, suffix, token) => Presets.CompressAsync(input, context, 9L * 1024 * 1024, suffix, token, maxSide: 2000));
        yield return new PresetAction("preset.web", "Pour le web", "", "pour le web",
            p => Pdf.IsPdf(p) || ImageFormats.IsImage(p),
            (input, context, suffix, token) => Presets.WebAsync(input, context, suffix, token));
        yield return new PresetAction("preset.print", "Pour imprimer", "", "pour impression",
            ImageFormats.IsImage,
            (input, context, suffix, token) => Presets.PrintAsync(input, context, suffix, token));
    }
}

internal static class Presets
{
    public static Task<string> CompressAsync(string input, ActionContext context, long target, string suffix, CancellationToken token, int maxSide = 0) =>
        Task.Run(() =>
        {
            if (Pdf.IsPdf(input))
            {
                var pdf = OutputPaths.ForFile(input, "pdf", context.OutputDirectory, suffix);
                try
                {
                    PdfCompressor.CompressToTarget(input, pdf, target);
                }
                catch
                {
                    OutputPaths.Discard(pdf);
                    throw;
                }

                return pdf;
            }

            var extension = ImageFormats.OutputExtensionFor(input) is "png" or "gif" ? "webp" : ImageFormats.OutputExtensionFor(input);
            if (extension is not ("jpg" or "webp" or "avif"))
            {
                extension = "jpg";
            }

            var output = OutputPaths.ForFile(input, extension, context.OutputDirectory, suffix);
            try
            {
                return ImageCompressor.ToTarget(input, output, target, extension, maxSide);
            }
            catch
            {
                OutputPaths.Discard(output);
                throw;
            }
        }, token);

    /// <summary>Web: pictures as WebP at 1920 px at most; PDF pictures squeezed hard.</summary>
    public static Task<string> WebAsync(string input, ActionContext context, string suffix, CancellationToken token) =>
        Task.Run(() =>
        {
            if (Pdf.IsPdf(input))
            {
                var pdf = OutputPaths.ForFile(input, "pdf", context.OutputDirectory, suffix);
                try
                {
                    PdfCompressor.Recompress(input, pdf, PdfCompressor.Ladder[3]);
                }
                catch
                {
                    OutputPaths.Discard(pdf);
                    throw;
                }

                return pdf;
            }

            var output = OutputPaths.ForFile(input, "webp", context.OutputDirectory, suffix);
            try
            {
                ImageFormats.Transform(input, output, "webp", image =>
                {
                    ImageToolAction.RemoveMetadata(image);
                    image.Resize(new MagickGeometry(1920, 1920) { Greater = true });
                    image.Quality = 78;
                });
            }
            catch
            {
                OutputPaths.Discard(output);
                throw;
            }

            return output;
        }, token);

    /// <summary>Print: one A4 page at 300 dpi, high quality.</summary>
    public static Task<string> PrintAsync(string input, ActionContext context, string suffix, CancellationToken token) =>
        Task.Run(() =>
        {
            var output = OutputPaths.ForFile(input, "pdf", context.OutputDirectory, suffix);
            try
            {
                ImageFormats.Transform(input, output, "pdf", image =>
                {
                    ImageToolAction.RemoveMetadata(image);
                    var landscape = image.Width > image.Height;
                    var (width, height) = landscape ? (3508u, 2480u) : (2480u, 3508u);
                    image.Resize(new MagickGeometry(width, height) { Greater = true });
                    image.Density = new Density(300);
                    image.Quality = 92;
                    image.Settings.Compression = CompressionMethod.JPEG;
                    image.Page = new MagickGeometry(0, 0, width, height);
                });
                PdfMetadata.Scrub(output);
            }
            catch
            {
                OutputPaths.Discard(output);
                throw;
            }

            return output;
        }, token);
}
