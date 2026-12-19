using System.Globalization;
using System.Text.RegularExpressions;
using Mandarine.Core.Converters;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using UglyToad.PdfPig.Content;

namespace Mandarine.Core;

/// <summary>A line of text with its place on the page. Units are PDF points, origin at the bottom left.</summary>
/// <param name="Y">Bottom of the box.</param>
/// <param name="Baseline">Where the glyphs sit: the text is drawn here.</param>
/// <param name="Color">0xRRGGBB.</param>
public sealed record PdfTextLine(
    int Page, string Text, double X, double Y, double Width, double Height, double Baseline,
    double FontSize, string Font, bool Bold, bool Italic, int Color);

/// <param name="Original">The line to hide, or null for text added on a blank spot.</param>
/// <param name="Replacement">The text to draw (its Text may be empty: the line is just erased).</param>
/// <param name="Background">0xRRGGBB of the page under the original, used to hide it.</param>
public sealed record PdfEdit(PdfTextLine? Original, PdfTextLine Replacement, int Background = 0xFFFFFF);

/// <param name="Scanned">Pages that are one big picture (a scan): their own text, if any, is an invisible OCR layer that cannot be trusted.</param>
public sealed record PdfContent(IReadOnlyList<(double Width, double Height)> Pages, IReadOnlyList<PdfTextLine> Lines, IReadOnlySet<int>? Scanned = null);

/// <summary>
/// Text editing without a PDF engine: lines are read with PdfPig, and a change is saved by painting the page
/// color over the old line and drawing the new text on top. The old text stays in the file, hidden.
/// </summary>
public static class PdfEditor
{
    public static PdfContent Read(string path)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(path);
        var pages = new List<(double, double)>();
        var lines = new List<PdfTextLine>();
        var scanned = new HashSet<int>();
        foreach (var page in document.GetPages())
        {
            if (IsScan(page))
            {
                scanned.Add(page.Number - 1);
            }

            if (page.Rotation.Value != 0)
            {
                throw new InvalidOperationException("Les pages pivotées ne sont pas prises en charge. Utilisez d'abord « Pivoter les pages ».");
            }

            pages.Add((page.Width, page.Height));
            lines.AddRange(LinesOf(page));
        }

        return new PdfContent(pages, lines, scanned);
    }

    /// <summary>True when a page is turned by its /Rotate entry (the editor works on upright pages only).</summary>
    public static bool HasRotatedPages(string path)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(path);
        return document.GetPages().Any(p => p.Rotation.Value != 0);
    }

    /// <summary>Writes a copy whose rotated pages are turned for good (drawn upright on a page of the displayed size); upright pages are copied as they are.</summary>
    public static void Uprighten(string input, string output)
    {
        var flat = Path.Combine(Path.GetTempPath(), $"mandarine-flat-{Guid.NewGuid():N}.pdf");
        try
        {
            var rotations = new List<int>();
            using (var source = PdfReader.Open(input, PdfDocumentOpenMode.Modify))
            {
                foreach (var page in source.Pages)
                {
                    rotations.Add(((page.Rotate % 360) + 360) % 360);
                    page.Rotate = 0;
                }

                source.Save(flat);
            }

            using var original = PdfReader.Open(flat, PdfDocumentOpenMode.Import);
            using var result = new PdfDocument();
            for (var i = 0; i < original.PageCount; i++)
            {
                if (rotations[i] == 0)
                {
                    result.AddPage(original.Pages[i]);
                    continue;
                }

                double w = original.Pages[i].Width.Point, h = original.Pages[i].Height.Point;
                var turned = rotations[i] is 90 or 270;
                var page = result.AddPage();
                page.Width = XUnit.FromPoint(turned ? h : w);
                page.Height = XUnit.FromPoint(turned ? w : h);
                using var graphics = XGraphics.FromPdfPage(page);
                using var form = XPdfForm.FromFile(flat);
                form.PageIndex = i;
                switch (rotations[i])
                {
                    case 90:
                        graphics.TranslateTransform(h, 0);
                        graphics.RotateTransform(90);
                        break;
                    case 180:
                        graphics.TranslateTransform(w, h);
                        graphics.RotateTransform(180);
                        break;
                    default:
                        graphics.TranslateTransform(0, w);
                        graphics.RotateTransform(270);
                        break;
                }

                graphics.DrawImage(form, 0, 0, w, h);
            }

            result.Save(output);
        }
        finally
        {
            if (File.Exists(flat))
            {
                File.Delete(flat);
            }
        }

        PdfMetadata.Scrub(output);
    }

    private static bool IsScan(Page page)
    {
        var area = page.Width * page.Height;
        return area > 0 && page.GetImages().Any(i => i.BoundingBox.Width * i.BoundingBox.Height >= 0.6 * area);
    }

    /// <summary>Turns the words an OCR found on a page picture (pixels at <paramref name="dpi"/>, y down) into editable lines.</summary>
    /// <param name="colorAt">Text color (0xRRGGBB) of the pixel box left, top, width, height.</param>
    public static IReadOnlyList<PdfTextLine> LinesFromWords(
        int page, IReadOnlyList<OcrWord> words, double dpi, double pageHeight, Func<double, double, double, double, int> colorAt)
    {
        var factor = 72.0 / dpi;
        var rows = new List<List<OcrWord>>();
        foreach (var word in words.Where(w => !string.IsNullOrWhiteSpace(w.Text) && w.Height > 0).OrderBy(w => w.Y + w.Height / 2))
        {
            var centre = word.Y + word.Height / 2;
            var row = rows.FirstOrDefault(r => Math.Abs(r.Average(w => w.Y + w.Height / 2) - centre) < 0.5 * Math.Max(word.Height, r.Max(w => w.Height)));
            if (row is null)
            {
                rows.Add([word]);
            }
            else
            {
                row.Add(word);
            }
        }

        var lines = new List<PdfTextLine>();
        foreach (var row in rows)
        {
            var current = new List<OcrWord>();
            foreach (var word in row.OrderBy(w => w.X))
            {
                // A wide gap is another column, not a space.
                if (current.Count > 0 && word.X - (current[^1].X + current[^1].Width) > 1.2 * word.Height)
                {
                    lines.Add(Build(current));
                    current.Clear();
                }

                current.Add(word);
            }

            if (current.Count > 0)
            {
                lines.Add(Build(current));
            }
        }

        return lines;

        PdfTextLine Build(List<OcrWord> group)
        {
            var text = string.Join(' ', group.Select(w => w.Text));
            var left = group.Min(w => w.X);
            var top = group.Min(w => w.Y);
            var bottom = group.Max(w => w.Y + w.Height);
            var height = bottom - top;
            var descender = text.IndexOfAny(['g', 'j', 'p', 'q', 'y', ',', ';']) >= 0;
            var tall = text.Any(c => char.IsUpper(c) || char.IsDigit(c) || "bdfhklt".Contains(c));
            var em = height / ((tall ? 0.72 : 0.5) + (descender ? 0.21 : 0));
            var baseline = bottom - (descender ? 0.21 * em : 0);
            return new PdfTextLine(page, text, left * factor, pageHeight - bottom * factor, (group.Max(w => w.X + w.Width) - left) * factor,
                height * factor, pageHeight - baseline * factor, Math.Clamp(em * factor, 4, 200), "Arial", false, false,
                colorAt(left, top, group.Max(w => w.X + w.Width) - left, height));
        }
    }

    private static IEnumerable<PdfTextLine> LinesOf(Page page)
    {
        var words = page.GetWords().Where(w => w.Letters.Count > 0 && w.Text.Trim().Length > 0).ToList();
        var rows = new List<(double Baseline, List<Word> Words)>();
        foreach (var word in words.OrderByDescending(Baseline))
        {
            var tolerance = 0.4 * SizeOf(word);
            var row = rows.FindIndex(r => Math.Abs(r.Baseline - Baseline(word)) < tolerance);
            if (row < 0)
            {
                rows.Add((Baseline(word), [word]));
            }
            else
            {
                rows[row].Words.Add(word);
            }
        }

        foreach (var (baseline, rowWords) in rows)
        {
            var current = new List<Word>();
            foreach (var word in rowWords.OrderBy(w => w.BoundingBox.Left))
            {
                // A wide gap is another column, not a space.
                if (current.Count > 0 && word.BoundingBox.Left - current[^1].BoundingBox.Right > 1.2 * SizeOf(word))
                {
                    yield return Build(page.Number - 1, baseline, current);
                    current.Clear();
                }

                current.Add(word);
            }

            if (current.Count > 0)
            {
                yield return Build(page.Number - 1, baseline, current);
            }
        }
    }

    private static PdfTextLine Build(int page, double baseline, List<Word> words)
    {
        var first = words[0].Letters[0];
        var left = words.Min(w => w.BoundingBox.Left);
        var right = words.Max(w => w.BoundingBox.Right);
        var bottom = words.Min(w => w.BoundingBox.Bottom);
        var top = words.Max(w => w.BoundingBox.Top);
        var (family, bold, italic) = ParseFont(first.FontName);
        var (r, g, b) = first.Color.ToRGBValues();
        var color = ((int)Math.Round(r * 255) << 16) | ((int)Math.Round(g * 255) << 8) | (int)Math.Round(b * 255);
        return new PdfTextLine(page, string.Join(' ', words.Select(w => w.Text)), left, bottom, right - left, top - bottom,
            baseline, SizeOf(words[0]), family, bold, italic, color);
    }

    private static double Baseline(Word word) => word.Letters[0].StartBaseLine.Y;

    private static double SizeOf(Word word) => Math.Max(1, word.Letters[0].PointSize);

    /// <summary>"ABCDEF+Arial-BoldMT" becomes ("Arial", bold), "TimesNewRomanPSMT" becomes "Times New Roman".</summary>
    internal static (string Family, bool Bold, bool Italic) ParseFont(string? name)
    {
        name ??= string.Empty;
        name = name[(name.IndexOf('+') + 1)..];
        var style = name;
        var cut = name.IndexOfAny(['-', ',']);
        if (cut >= 0)
        {
            name = name[..cut];
        }

        name = Regex.Replace(name, "(PSMT|MT|PS)$", string.Empty);
        name = Regex.Replace(name, "([a-z])([A-Z])", "$1 $2");
        var bold = Regex.IsMatch(style, "Bold|Black|Heavy", RegexOptions.IgnoreCase);
        var italic = Regex.IsMatch(style, "Italic|Oblique", RegexOptions.IgnoreCase);
        return (name.Length == 0 ? "Arial" : name, bold, italic);
    }

    /// <summary>Writes the edited copy. Saved aside then moved, so that the output may be the input file.</summary>
    public static void Save(string input, string output, IReadOnlyList<PdfEdit> edits, IReadOnlyList<PdfStamp>? stamps = null)
    {
        try
        {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }
        catch (InvalidOperationException)
        {
            // Already set earlier in this process.
        }

        PdfDocument document;
        try
        {
            document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException("Ce PDF ne peut pas être modifié (protégé par un mot de passe ou format non pris en charge).", ex);
        }

        // Two passes: PDFsharp drops a rewritten content stream when it then appends its own drawing,
        // so the cleaned document goes through memory and is reopened before drawing.
        var cleaned = false;
        foreach (var group in edits.GroupBy(e => e.Replacement.Page))
        {
            cleaned |= RemoveOriginalText(document.Pages[group.Key], group.Where(e => e.Original is not null).Select(e => e.Original!).ToList());
        }

        if (cleaned)
        {
            var memory = new MemoryStream();
            document.Save(memory, closeStream: false);
            document.Dispose();
            memory.Position = 0;
            document = PdfReader.Open(memory, PdfDocumentOpenMode.Modify);
        }

        var temporary = output + ".mandarine.tmp";
        using (document)
        {
            stamps ??= [];
            foreach (var pageIndex in edits.Select(e => e.Replacement.Page).Union(stamps.Select(s => s.Page)).Order())
            {
                var group = edits.Where(e => e.Replacement.Page == pageIndex);
                var page = document.Pages[pageIndex];
                var height = page.Height.Point;
                var originX = page.MediaBox.X1;
                var originY = page.MediaBox.Y1;
                using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                foreach (var edit in group)
                {
                    if (edit.Original is { } o)
                    {
                        // A little margin: the glyph outlines go slightly past the measured box.
                        graphics.DrawRectangle(new XSolidBrush(ToColor(edit.Background)),
                            o.X - originX - 1, height - (o.Y - originY + o.Height) - 1, o.Width + 2, o.Height + 2);
                    }

                    var r = edit.Replacement;
                    if (r.Text.Length > 0)
                    {
                        graphics.DrawString(r.Text, CreateFont(r), new XSolidBrush(ToColor(r.Color)),
                            r.X - originX, height - (r.Baseline - originY), XStringFormats.BaseLineLeft);
                    }
                }

                foreach (var stamp in stamps.Where(s => s.Page == pageIndex))
                {
                    using var image = XImage.FromStream(new MemoryStream(stamp.Image));
                    graphics.DrawImage(image, stamp.X, stamp.Y, stamp.Width, stamp.Height);
                }
            }

            foreach (var pageIndex in edits.Select(e => e.Replacement.Page).Distinct())
            {
                ShowText(document.Pages[pageIndex]);
            }

            try
            {
                document.Save(temporary);
                File.Move(temporary, output, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        PdfMetadata.Scrub(output);
    }

    /// <summary>
    /// Makes the text drawn by PDFsharp (the last content stream of the page) visible. A scan with a hidden OCR layer ends on
    /// "3 Tr" (invisible text) and viewers keep that mode past q/Q: the new text would be drawn invisible, a blank gap.
    /// </summary>
    private static void ShowText(PdfPage page)
    {
        if (page.Elements.GetArray("/Contents") is not { } streams
            || streams.Elements.Count == 0
            || ((PdfReference)streams.Elements[^1]).Value is not PdfDictionary { Stream: { } stream } last)
        {
            return;
        }

        var text = System.Text.Encoding.Latin1.GetString(stream.UnfilteredValue);
        last.Stream.Value = System.Text.Encoding.Latin1.GetBytes(text.Replace("BT\n", "BT\n0 Tr\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// Drops the text-showing operators of the replaced lines from the page content, so that the old text is gone from the
    /// file (copy, search, redaction). The start of each text run is found by following the matrices; a run that continues
    /// the previous one has no position of its own and follows its decision. Text inside form XObjects is not reached,
    /// and a page this cannot parse is left as it is: the cover rectangle still hides the old text.
    /// </summary>
    private static bool RemoveOriginalText(PdfPage page, IReadOnlyList<PdfTextLine> lines)
    {
        if (lines.Count == 0)
        {
            return false;
        }

        try
        {
            var sequence = ContentReader.ReadContent(page);
            var kept = new CSequence();
            double[] ctm = [1, 0, 0, 1, 0, 0], tm = [1, 0, 0, 1, 0, 0], tlm = [1, 0, 0, 1, 0, 0];
            var stack = new Stack<double[]>();
            double leading = 0;
            var removing = false;
            var positioned = false;
            var removedAny = false;

            bool Inside()
            {
                var m = Multiply(tm, ctm);
                return lines.Any(l => Math.Abs(m[5] - l.Baseline) < 0.35 * Math.Max(l.Height, l.FontSize)
                    && m[4] >= l.X - 2 && m[4] <= l.X + l.Width);
            }

            foreach (var item in sequence)
            {
                if (item is not COperator op)
                {
                    kept.Add(item);
                    continue;
                }

                var n = op.Operands.Select(Number).ToArray();
                switch (op.OpCode.OpCodeName)
                {
                    case OpCodeName.q:
                        stack.Push(ctm);
                        break;
                    case OpCodeName.Q:
                        ctm = stack.Count > 0 ? stack.Pop() : ctm;
                        break;
                    case OpCodeName.cm when n.Length == 6:
                        ctm = Multiply(n, ctm);
                        break;
                    case OpCodeName.BT:
                        tm = tlm = [1, 0, 0, 1, 0, 0];
                        positioned = true;
                        break;
                    case OpCodeName.Tm when n.Length == 6:
                        tm = tlm = n;
                        positioned = true;
                        break;
                    case OpCodeName.Td when n.Length == 2:
                        tlm = tm = Multiply([1, 0, 0, 1, n[0], n[1]], tlm);
                        positioned = true;
                        break;
                    case OpCodeName.TD when n.Length == 2:
                        leading = -n[1];
                        tlm = tm = Multiply([1, 0, 0, 1, n[0], n[1]], tlm);
                        positioned = true;
                        break;
                    case OpCodeName.TL when n.Length == 1:
                        leading = n[0];
                        break;
                    case OpCodeName.Tx:
                        tlm = tm = Multiply([1, 0, 0, 1, 0, -leading], tlm);
                        positioned = true;
                        break;
                }

                var shows = op.OpCode.OpCodeName is OpCodeName.Tj or OpCodeName.TJ or OpCodeName.QuoteSingle or OpCodeName.QuoteDouble;
                if (shows)
                {
                    if (op.OpCode.OpCodeName is OpCodeName.QuoteSingle or OpCodeName.QuoteDouble)
                    {
                        tlm = tm = Multiply([1, 0, 0, 1, 0, -leading], tlm);
                        positioned = true;
                    }

                    if (positioned)
                    {
                        removing = Inside();
                    }

                    positioned = false;
                    if (removing)
                    {
                        removedAny = true;
                        continue;
                    }
                }

                kept.Add(op);
            }

            if (removedAny)
            {
                var bytes = System.Text.Encoding.Latin1.GetBytes(Serialize(kept));
                var content = new PdfDictionary(page.Owner);
                content.CreateStream(bytes);
                page.Owner.Internals.AddObject(content);
                page.Elements.SetReference("/Contents", content);
            }

            return removedAny;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unusual content: keep the original text under the cover.
            return false;
        }
    }

    /// <summary>Content stream text for the operators kept. Anything unexpected throws: the page is then left untouched.</summary>
    private static string Serialize(CSequence sequence)
    {
        var text = new System.Text.StringBuilder();
        foreach (var item in sequence)
        {
            if (item is not COperator op)
            {
                throw new NotSupportedException();
            }

            foreach (var operand in op.Operands)
            {
                WriteOperand(text, operand);
                text.Append(' ');
            }

            text.Append(op.OpCode.Name).Append('\n');
        }

        return text.ToString();
    }

    private static void WriteOperand(System.Text.StringBuilder text, CObject operand)
    {
        var invariant = CultureInfo.InvariantCulture;
        switch (operand)
        {
            case CInteger i:
                text.Append(i.Value.ToString(invariant));
                break;
            case CReal r:
                text.Append(r.Value.ToString("0.##########", invariant));
                break;
            case CName n:
                text.Append(n.Name);
                break;
            case CString s:
                text.Append('(');
                foreach (var c in s.Value)
                {
                    if (c is '\\' or '(' or ')')
                    {
                        text.Append('\\').Append(c);
                    }
                    else if (c is < ' ' or > '~')
                    {
                        text.Append('\\').Append(Convert.ToString(c & 0xFF, 8).PadLeft(3, '0'));
                    }
                    else
                    {
                        text.Append(c);
                    }
                }

                text.Append(')');
                break;
            case CArray a:
                text.Append('[');
                foreach (var element in a)
                {
                    WriteOperand(text, element);
                    text.Append(' ');
                }

                text.Append(']');
                break;
            default:
                throw new NotSupportedException();
        }
    }

    private static double Number(CObject value) => value switch
    {
        CInteger i => i.Value,
        CReal r => r.Value,
        _ => double.NaN,
    };

    /// <summary>PDF matrices [a b c d e f]: the result applies <paramref name="first"/>, then <paramref name="second"/>.</summary>
    private static double[] Multiply(double[] first, double[] second) =>
    [
        first[0] * second[0] + first[1] * second[2],
        first[0] * second[1] + first[1] * second[3],
        first[2] * second[0] + first[3] * second[2],
        first[2] * second[1] + first[3] * second[3],
        first[4] * second[0] + first[5] * second[2] + second[4],
        first[4] * second[1] + first[5] * second[3] + second[5],
    ];

    private static XColor ToColor(int rgb) => XColor.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

    private static XFont CreateFont(PdfTextLine line)
    {
        var style = (line.Bold ? XFontStyleEx.Bold : XFontStyleEx.Regular) | (line.Italic ? XFontStyleEx.Italic : XFontStyleEx.Regular);
        try
        {
            return new XFont(line.Font, line.FontSize, style);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // Font not installed on this PC: the closest common one.
            return new XFont("Arial", line.FontSize, style);
        }
    }
}

/// <summary>An image (a signature) placed on a page; X and Y are the top-left corner in points from the top-left of the page.</summary>
public sealed record PdfStamp(int Page, double X, double Y, double Width, double Height, byte[] Image);
