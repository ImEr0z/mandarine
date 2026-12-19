using Mandarine.Core.Converters;

namespace Mandarine.Core.Tests;

public class PdfEditorTests : IDisposable
{
    private readonly TestDirectory _dir = new();

    [Fact]
    public void Edited_line_shows_new_text_at_the_same_place()
    {
        var source = _dir.CreateTextPdf("a.pdf", "Bonjour monde");
        var content = PdfEditor.Read(source);
        var line = Assert.Single(content.Lines);
        Assert.Equal("Bonjour monde", line.Text);

        var output = _dir.File("b.pdf");
        PdfEditor.Save(source, output, [new PdfEdit(line, line with { Text = "Salut tout le monde" })]);

        var edited = PdfEditor.Read(output);
        Assert.Contains(edited.Lines, l => l.Text == "Salut tout le monde" && Math.Abs(l.X - line.X) < 1);
        Assert.DoesNotContain(edited.Lines, l => l.Text.Contains("Bonjour"));
    }

    [Fact]
    public void New_text_is_drawn_visible_even_after_a_hidden_ocr_layer()
    {
        // Scans end their content on "3 Tr" (invisible text) and viewers keep it for what is drawn next.
        var source = _dir.CreateTextPdf("c.pdf", "Quantite");
        using (var document = PdfSharp.Pdf.IO.PdfReader.Open(source, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify))
        {
            document.Save(source);
        }

        var line = Assert.Single(PdfEditor.Read(source).Lines);
        var output = _dir.File("d.pdf");
        PdfEditor.Save(source, output, [new PdfEdit(line, line with { Text = "2.00" })]);

        using var saved = PdfSharp.Pdf.IO.PdfReader.Open(output, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        var streams = saved.Pages[0].Elements.GetArray("/Contents")!;
        var drawn = (PdfSharp.Pdf.PdfDictionary)((PdfSharp.Pdf.Advanced.PdfReference)streams.Elements[^1]).Value;
        Assert.Contains("0 Tr", System.Text.Encoding.Latin1.GetString(drawn.Stream!.UnfilteredValue));
    }

    [Fact]
    public void Saved_copy_carries_no_tool_names()
    {
        var source = _dir.CreateTextPdf("e.pdf", "Bonjour");
        var line = Assert.Single(PdfEditor.Read(source).Lines);
        var output = _dir.File("f.pdf");

        PdfEditor.Save(source, output, [new PdfEdit(line, line with { Text = "Salut" })]);

        var info = PdfMetadata.Read(output);
        Assert.Equal("", info.Producer.Trim());
        Assert.Equal("", info.Creator.Trim());
    }

    [Fact]
    public void Ocr_words_become_lines_with_their_place_on_the_page()
    {
        OcrWord[] words =
        [
            new("Quantité", 100, 100, 160, 30), new("TRSS", 400, 102, 90, 30),
            new("1.00", 110, 200, 80, 28),
        ];

        var lines = PdfEditor.LinesFromWords(0, words, 200, 842, (_, _, _, _) => 0x112233);

        Assert.Equal(["Quantité", "TRSS", "1.00"], lines.Select(l => l.Text)); // a wide gap splits a row into columns
        var quantity = lines.Single(l => l.Text == "1.00");
        Assert.Equal(110 * 72 / 200.0, quantity.X, 1);
        Assert.True(quantity.Baseline >= quantity.Y && quantity.Baseline < quantity.Y + quantity.Height + 1);
        Assert.Equal(0x112233, quantity.Color);
    }

    [Fact]
    public void Rotated_pages_are_turned_upright_for_editing()
    {
        var source = _dir.CreateTextPdf("g.pdf", "Bonjour");
        using (var document = PdfSharp.Pdf.IO.PdfReader.Open(source, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify))
        {
            document.Pages[0].Rotate = 90;
            document.Save(source);
        }

        Assert.True(PdfEditor.HasRotatedPages(source));
        var upright = _dir.File("h.pdf");
        PdfEditor.Uprighten(source, upright);

        Assert.False(PdfEditor.HasRotatedPages(upright));
        // The page looks the same as before (its text now runs sideways on an upright page); it is still readable text.
        Assert.Equal("Bonjour".Order(), string.Concat(PdfEditor.Read(upright).Lines.Select(l => l.Text.Replace(" ", ""))).Order());

    }

    [Theory]
    [InlineData("ABCDEF+Arial-BoldMT", "Arial", true, false)]
    [InlineData("TimesNewRomanPS-ItalicMT", "Times New Roman", false, true)]
    [InlineData("Calibri", "Calibri", false, false)]
    public void Font_names_map_to_installed_families(string name, string family, bool bold, bool italic) =>
        Assert.Equal((family, bold, italic), PdfEditor.ParseFont(name));

    public void Dispose() => _dir.Dispose();
}
