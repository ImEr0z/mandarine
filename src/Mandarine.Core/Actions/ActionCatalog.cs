using Mandarine.Core.Converters;

namespace Mandarine.Core.Actions;

/// <summary>Every action Mandarine knows, in display order.</summary>
public sealed class ActionCatalog
{
    // Order = order on the wheel: the most useful targets first (8 slices before "Plus…").
    public static readonly IReadOnlyList<string> ImageTargets = ["png", "jpg", "pdf", "webp", "avif", "gif", "bmp", "tiff", "ico", "jxl"];

    public ActionCatalog()
        : this(BuildDefault())
    {
    }

    public ActionCatalog(IEnumerable<FileAction> actions)
    {
        All = actions.ToList();
        var duplicate = All.GroupBy(a => a.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Action en double : {duplicate.Key}");
        }
    }

    public IReadOnlyList<FileAction> All { get; }

    /// <summary>Actions applicable to the whole selection: conversions first, then tools.</summary>
    public IReadOnlyList<FileAction> For(IReadOnlyList<string> inputs)
    {
        if (inputs.Count == 0)
        {
            return [];
        }

        using var _ = FileKinds.CacheScope();
        return All.Where(a => a.IsAvailableFor(inputs)).OrderBy(a => a.Group).ToList();
    }

    public FileAction? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// Only what Mandarine does on its own (images, PDF, data, archives, files): nothing that needs
    /// FFmpeg or LibreOffice to be installed. This is what the app ships with for now; the full
    /// catalog (audio, video, Office documents) stays available to the tests and a later version.
    /// </summary>
    public static ActionCatalog SelfContained() =>
        new(BuildDefault().Where(a => a.Requires == ExternalTool.None));

    private static IEnumerable<FileAction> BuildDefault()
    {
        // First: with several files selected, merging is what people want most.
        yield return new PdfMergeAction();

        foreach (var ext in ImageTargets)
        {
            yield return new ImageConvertAction(ext);
        }

        yield return new PdfToImagesAction("png");
        yield return new PdfToImagesAction("jpg");
        yield return new PdfToTextAction();

        foreach (var action in MediaActions.All()
                     .Concat(OfficeConvertAction.All())
                     .Concat(MarkupActions.All())
                     .Concat(DataActions.All())
                     .Concat(ImageToolAction.All())
                     .Concat(PresetAction.All()))
        {
            yield return action;
        }

        yield return new ImageDataUriAction();
        yield return new PdfSplitAction();
        yield return new PdfRotateAction();
        yield return new PdfDeletePagesAction();
        yield return new PdfExtractPagesAction();
        yield return new PdfPageNumbersAction();
        yield return new PdfWatermarkAction();
        yield return new PdfCropAction();
        yield return new PdfExtractImagesAction();
        yield return new PdfTablesAction();
        yield return new ImagesToPdfAction();
        yield return new PdfProtectAction();
        yield return new PdfUnlockAction();
        yield return new PdfRepairAction();
        yield return new ExtractAction();
        yield return new ZipAction();
        yield return new HashAction();
        yield return new CopyPathAction();
    }
}
