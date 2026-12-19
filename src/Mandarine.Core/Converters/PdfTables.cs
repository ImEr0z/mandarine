using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Mandarine.Core.Actions;
using UglyToad.PdfPig.Content;

namespace Mandarine.Core.Converters;

/// <summary>A table found on a page: rows of cells, every row as long as the table is wide.</summary>
public sealed record PdfTable(int Page, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// Finds tables in the text of a PDF without any engine: words are grouped into rows, a row is cut into cells at the wide gaps,
/// consecutive rows with several cells form a table, and the cells are put in the columns their horizontal span falls in.
/// A heuristic: it reads aligned text well (invoices, statements) and misses tables drawn only by lines with no text alignment.
/// </summary>
public static partial class PdfTables
{
    private sealed record Cell(string Text, double Left, double Right);

    public static IReadOnlyList<PdfTable> Extract(string path)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(path);
        var tables = new List<PdfTable>();
        foreach (var page in document.GetPages())
        {
            tables.AddRange(OfPage(page));
        }

        return tables;
    }

    private static IEnumerable<PdfTable> OfPage(Page page)
    {
        var words = page.GetWords().Where(w => w.Letters.Count > 0 && w.Text.Trim().Length > 0).ToList();
        var rows = new List<(double Baseline, double Size, List<Word> Words)>();
        foreach (var word in words.OrderByDescending(w => w.Letters[0].StartBaseLine.Y))
        {
            var baseline = word.Letters[0].StartBaseLine.Y;
            var size = Math.Max(1, word.Letters[0].PointSize);
            var row = rows.FindIndex(r => Math.Abs(r.Baseline - baseline) < 0.4 * size);
            if (row < 0)
            {
                rows.Add((baseline, size, [word]));
            }
            else
            {
                rows[row].Words.Add(word);
            }
        }

        // Top of the page first; each row becomes its cells.
        var cellRows = rows.OrderByDescending(r => r.Baseline).Select(r => (r.Size, Cells: Cut(r.Words, r.Size))).ToList();
        var group = new List<(double Size, List<Cell> Cells)>();
        foreach (var row in cellRows)
        {
            if (row.Cells.Count >= 2)
            {
                group.Add(row);
                continue;
            }

            if (Build(page.Number, group) is { } done)
            {
                yield return done;
            }

            group = [];
        }

        if (Build(page.Number, group) is { } last)
        {
            yield return last;
        }
    }

    /// <summary>A wide gap between two words is a column break, a narrow one is a space.</summary>
    private static List<Cell> Cut(List<Word> words, double size)
    {
        var cells = new List<Cell>();
        var current = new List<Word>();
        foreach (var word in words.OrderBy(w => w.BoundingBox.Left))
        {
            if (current.Count > 0 && word.BoundingBox.Left - current[^1].BoundingBox.Right > 0.8 * size)
            {
                cells.Add(Join(current));
                current.Clear();
            }

            current.Add(word);
        }

        if (current.Count > 0)
        {
            cells.Add(Join(current));
        }

        return cells;

        static Cell Join(List<Word> group) =>
            new(string.Join(' ', group.Select(w => w.Text)), group.Min(w => w.BoundingBox.Left), group.Max(w => w.BoundingBox.Right));
    }

    private static PdfTable? Build(int page, List<(double Size, List<Cell> Cells)> rows)
    {
        if (rows.Count < 2)
        {
            return null;
        }

        // Columns: the horizontal spans of all the cells, merged where they overlap.
        var spans = rows.SelectMany(r => r.Cells).OrderBy(c => c.Left).Select(c => (c.Left, c.Right)).ToList();
        var columns = new List<(double Left, double Right)>();
        foreach (var (left, right) in spans)
        {
            if (columns.Count > 0 && left <= columns[^1].Right)
            {
                columns[^1] = (columns[^1].Left, Math.Max(columns[^1].Right, right));
            }
            else
            {
                columns.Add((left, right));
            }
        }

        if (columns.Count < 2)
        {
            return null;
        }

        var grid = new List<IReadOnlyList<string>>();
        foreach (var (_, cells) in rows)
        {
            var line = new string[columns.Count];
            Array.Fill(line, string.Empty);
            foreach (var cell in cells)
            {
                var index = columns.FindIndex(c => cell.Left <= c.Right && cell.Right >= c.Left);
                if (index >= 0)
                {
                    line[index] = line[index].Length == 0 ? cell.Text : line[index] + " " + cell.Text;
                }
            }

            grid.Add(line);
        }

        return new PdfTable(page, grid);
    }

    [GeneratedRegex(@"^-?(0|[1-9]\d{0,14})([.,]\d+)?$")]
    private static partial Regex Number();

    /// <summary>A minimal .xlsx: one sheet per table, numbers stored as numbers (the comma decimal of French text included).</summary>
    public static void WriteWorkbook(IReadOnlyList<PdfTable> tables, string output)
    {
        using var stream = File.Create(output);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);

        static void Entry(ZipArchive archive, string name, string content)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }

        var names = new List<string>();
        for (var i = 0; i < tables.Count; i++)
        {
            var name = $"Page {tables[i].Page}" + (tables.Count(t => t.Page == tables[i].Page) > 1 ? $" - {tables.Take(i + 1).Count(t => t.Page == tables[i].Page)}" : string.Empty);
            names.Add(name);
        }

        Entry(zip, "[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
            + string.Concat(tables.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"))
            + "</Types>");
        Entry(zip, "_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Entry(zip, "xl/workbook.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" "
            + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>"
            + string.Concat(names.Select((n, i) => $"<sheet name=\"{Escape(n)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>"))
            + "</sheets></workbook>");
        Entry(zip, "xl/_rels/workbook.xml.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + string.Concat(tables.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
            + "</Relationships>");

        for (var i = 0; i < tables.Count; i++)
        {
            var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            for (var r = 0; r < tables[i].Rows.Count; r++)
            {
                sheet.Append($"<row r=\"{r + 1}\">");
                for (var c = 0; c < tables[i].Rows[r].Count; c++)
                {
                    var text = tables[i].Rows[r][c];
                    if (text.Length == 0)
                    {
                        continue;
                    }

                    var reference = ColumnName(c) + (r + 1);
                    sheet.Append(Number().IsMatch(text)
                        ? $"<c r=\"{reference}\"><v>{text.Replace(',', '.')}</v></c>"
                        : $"<c r=\"{reference}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");
                }

                sheet.Append("</row>");
            }

            sheet.Append("</sheetData></worksheet>");
            Entry(zip, $"xl/worksheets/sheet{i + 1}.xml", sheet.ToString());
        }
    }

    private static string Escape(string text) =>
        new(System.Security.SecurityElement.Escape(text).Where(c => c >= ' ' || c is '\t' or '\n' or '\r').ToArray());

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        for (var n = index; n >= 0; n = n / 26 - 1)
        {
            name = (char)('A' + n % 26) + name;
        }

        return name;
    }
}

/// <summary>Tables of a PDF into an Excel workbook, one sheet per table.</summary>
internal sealed class PdfTablesAction : PerFileAction
{
    public override string Id => "pdf.tables";

    public override string Title => "Tableaux vers Excel";

    public override string Glyph => "";

    public override ActionGroup Group => ActionGroup.Tools;

    public override bool Accepts(string path) => Pdf.IsPdf(path);

    protected override Task<string> ProcessAsync(
        string input, ActionContext context, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var tables = PdfTables.Extract(input);
            if (tables.Count == 0)
            {
                throw new InvalidOperationException("Aucun tableau repéré dans ce PDF. Si c'est un scan, passez d'abord par « PDF cherchable ».");
            }

            var output = OutputPaths.ForFile(input, "xlsx", context.OutputDirectory, "tableaux");
            try
            {
                PdfTables.WriteWorkbook(tables, output);
            }
            catch
            {
                OutputPaths.Discard(output);
                throw;
            }

            return output;
        }, cancellationToken);
}
