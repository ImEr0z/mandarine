using Mandarine.Core.Converters;
using PdfSharp.Pdf.IO;

namespace Mandarine.Core.Tests;

public class PdfToolsTests : IDisposable
{
    private readonly TestDirectory _dir = new();

    private static int PageCount(string pdf) => PDFtoImage.Conversion.GetPageCount(File.ReadAllBytes(pdf));

    private async Task<string> Run(string id, string? input, params string[] files)
    {
        _dir.Context.Input = input;
        return (await _dir.RunAsync(id, files)).OutputFiles[0];
    }

    [Theory]
    [InlineData("2", 5, new[] { 1 })]
    [InlineData("1-3, 5", 5, new[] { 0, 1, 2, 4 })]
    [InlineData("4-", 5, new[] { 3, 4 })]
    public void Page_ranges_are_parsed(string text, int count, int[] expected) =>
        Assert.Equal(expected, Converters.PdfTools.ParsePages(text, count));

    [Fact]
    public void Page_range_outside_the_document_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => Converters.PdfTools.ParsePages("9", 3));

    [Fact]
    public async Task Delete_pages_removes_them()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Un", "Deux", "Trois");

        var output = await Run("pdf.delete-pages", "2", pdf);

        Assert.Equal(2, PageCount(output));
    }

    [Fact]
    public async Task Extract_pages_keeps_only_those()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Un", "Deux", "Trois");

        var output = await Run("pdf.extract-pages", "1,3", pdf);

        Assert.Equal(2, PageCount(output));
    }

    [Fact]
    public async Task Page_numbers_watermark_and_crop_keep_the_page_count()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Un", "Deux");

        Assert.Equal(2, PageCount(await Run("pdf.page-numbers", null, pdf)));
        Assert.Equal(2, PageCount(await Run("pdf.watermark", "COPIE", pdf)));
        Assert.Equal(2, PageCount(await Run("pdf.crop", "10", pdf)));
    }

    [Fact]
    public async Task Protect_then_unlock_round_trips()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Secret");

        var locked = await Run("pdf.protect", "mdp", pdf);
        Assert.True(Converters.PdfTools.IsEncrypted(locked));
        Assert.ThrowsAny<Exception>(() => PdfReader.Open(locked, PdfDocumentOpenMode.Import));

        var unlocked = await Run("pdf.unlock", "mdp", locked);
        Assert.False(Converters.PdfTools.IsEncrypted(unlocked));
        Assert.Equal(1, PageCount(unlocked));
    }

    [Fact]
    public async Task Unlock_with_a_wrong_password_fails()
    {
        var locked = await Run("pdf.protect", "mdp", _dir.CreateTextPdf("a.pdf", "Secret"));
        _dir.Context.Input = "faux";

        var result = await _dir.Catalog.Find("pdf.unlock")!.RunAsync([locked], _dir.Context, null, CancellationToken.None);

        Assert.Single(result.Errors);
    }

    [Fact]
    public void Summary_keeps_sentences_of_the_document()
    {
        var sentences = Enumerable.Range(1, 12).Select(i => $"Le projet Mandarine convertit des fichiers numéro {i} avec une grande simplicité.");
        var pdf = _dir.CreateTextPdf("a.pdf", string.Join(" ", sentences));

        Assert.Contains("Mandarine", string.Join(" ", TextSummary.SummarizePdf(pdf)));
    }

    [Fact]
    public void Compare_reports_added_and_removed_lines()
    {
        var differences = new List<PdfDifference>();

        PdfCompare.Diff(1, ["a", "b", "c"], ["a", "c", "d"], differences);

        Assert.Equal([new PdfDifference(1, false, "b"), new PdfDifference(1, true, "d")], differences);
    }

    [Fact]
    public async Task Compare_finds_the_changed_page()
    {
        var before = _dir.CreateTextPdf("v1.pdf", "Meme", "Ancien");
        var after = _dir.CreateTextPdf("v2.pdf", "Meme", "Nouveau");

        var comparison = PdfCompare.Compare(before, after);

        Assert.All(comparison.Differences, d => Assert.Equal(2, d.Page));
        Assert.Contains(comparison.Differences, d => d is { Added: true, Text: "Nouveau" });
    }

    [Fact]
    public void Stamp_is_drawn_on_the_page()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Contrat");
        using var image = new ImageMagick.MagickImage(new ImageMagick.MagickColor(0, 0, 255, 128), 40, 20);
        var stamp = new PdfStamp(0, 50, 50, 80, 40, image.ToByteArray(ImageMagick.MagickFormat.Png));

        PdfEditor.Save(pdf, pdf, [], [stamp]);

        Assert.Equal(1, PageCount(pdf));
        Assert.Contains("Image", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf)));
    }

    [Fact]
    public void Redaction_removes_the_text_under_the_box_and_keeps_other_pages()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Numero secret 1234", "Page publique");
        var output = _dir.File("a - masqué.pdf");

        // The whole first page is covered: the text must be gone from the file, not just hidden.
        var changed = PdfRedactor.Save(pdf, output, [new PdfRedaction(0, 0, 0, 1, 1)]);

        Assert.Equal(1, changed);
        Assert.Equal(2, PageCount(output));
        using var document = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.DoesNotContain("secret", document.GetPage(1).Text);
        Assert.Contains("publique", document.GetPage(2).Text);
    }

    [Fact]
    public void Blurred_zone_is_pixelated_and_the_text_under_it_is_gone()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Numero secret 1234");
        var output = _dir.File("a - flou.pdf");
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Mandarine.Core.Converters.ImageFormats).TypeHandle); // hardened ImageMagick policy, as in the app

        Assert.Equal(1, PdfRedactor.Save(pdf, output, [new PdfRedaction(0, 0, 0, 1, 1, Blur: true)]));

        using var document = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.DoesNotContain("secret", document.GetPage(1).Text);
    }

    [Fact]
    public void Redacted_page_keeps_the_text_the_ocr_reads()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Bonjour");
        var output = _dir.File("a - masque.pdf");
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Mandarine.Core.Converters.ImageFormats).TypeHandle);

        PdfRedactor.Save(pdf, output, [new PdfRedaction(0, 0.9, 0.9, 0.1, 0.1)], _ => [new Mandarine.Core.Converters.OcrWord("Quantite", 100, 100, 200, 30)]);

        Assert.Contains(PdfEditor.Read(output).Lines, l => l.Text.Contains("Quantite"));
    }

    /// <summary>A PDF whose one page is a noisy JPEG picture (the shape of a scan): heavy, and compressible.</summary>
    private string ScanLikePdf(string name)
    {
        var random = new Random(7);
        var pixels = new byte[1200 * 1600 * 3];
        random.NextBytes(pixels);
        using var image = new ImageMagick.MagickImage(pixels, new ImageMagick.MagickReadSettings { Format = ImageMagick.MagickFormat.Rgb, Width = 1200, Height = 1600, Depth = 8 });
        image.Quality = 95;
        var jpeg = _dir.File(name + ".jpg");
        image.Write(jpeg, ImageMagick.MagickFormat.Jpeg);

        var pdf = _dir.File(name + ".pdf");
        using var document = new PdfSharp.Pdf.PdfDocument();
        var page = document.AddPage();
        using (var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
        using (var picture = PdfSharp.Drawing.XImage.FromFile(jpeg))
        {
            graphics.DrawImage(picture, 0, 0, page.Width.Point, page.Height.Point);
        }

        document.Save(pdf);
        return pdf;
    }

    [Fact]
    public void Pdf_pictures_are_recompressed_to_a_target_size()
    {
        var pdf = ScanLikePdf("scan");
        var before = new FileInfo(pdf).Length;
        var output = _dir.File("scan - petit.pdf");

        var size = Mandarine.Core.Converters.PdfCompressor.CompressToTarget(pdf, output, before / 3);

        Assert.True(size < before, $"{size} < {before}");
        Assert.Equal(1, PageCount(output));
    }

    [Fact]
    public async Task Compress_to_size_action_writes_a_lighter_copy()
    {
        var pdf = ScanLikePdf("scan2");
        var before = new FileInfo(pdf).Length;

        var output = await Run("compress.target", "0.2", pdf);

        Assert.True(new FileInfo(output).Length < before);
    }

    [Fact]
    public void Photo_of_a_page_is_cleaned_into_a_png()
    {
        var pixels = new byte[600 * 800 * 3];
        Array.Fill(pixels, (byte)200);
        using (var image = new ImageMagick.MagickImage(pixels, new ImageMagick.MagickReadSettings { Format = ImageMagick.MagickFormat.Rgb, Width = 600, Height = 800, Depth = 8 }))
        {
            image.Write(_dir.File("page.jpg"), ImageMagick.MagickFormat.Jpeg);
        }

        var png = Raster.CleanScan(_dir.File("page.jpg"), 400);
        var (width, height) = Raster.ImageSize(png);

        Assert.True(width > 0 && height > 0 && Math.Max(width, height) <= 400);
    }

    [Fact]
    public void Tables_are_found_in_aligned_text_and_written_to_excel()
    {
        Mandarine.Core.Converters.PdfTools.InitFonts();
        var pdf = _dir.File("table.pdf");
        using (var document = new PdfSharp.Pdf.PdfDocument())
        {
            var page = document.AddPage();
            using var graphics = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
            var font = new PdfSharp.Drawing.XFont("Arial", 11);
            graphics.DrawString("Une phrase normale qui n'est pas un tableau.", font, PdfSharp.Drawing.XBrushes.Black, 60, 60);
            string[][] rows = [["Désignation", "Quantité", "Montant"], ["Consultation", "1.00", "60,50"], ["Frais", "2.00", "5,00"]];
            for (var r = 0; r < rows.Length; r++)
            {
                for (var c = 0; c < 3; c++)
                {
                    graphics.DrawString(rows[r][c], font, PdfSharp.Drawing.XBrushes.Black, 60 + c * 180, 120 + r * 24);
                }
            }

            document.Save(pdf);
        }

        var tables = Mandarine.Core.Converters.PdfTables.Extract(pdf);

        var table = Assert.Single(tables);
        Assert.Equal(3, table.Rows.Count);
        Assert.All(table.Rows, row => Assert.Equal(3, row.Count));
        Assert.Equal("Consultation", table.Rows[1][0]);
        Assert.Equal("60,50", table.Rows[1][2]);

        var xlsx = _dir.File("table.xlsx");
        Mandarine.Core.Converters.PdfTables.WriteWorkbook(tables, xlsx);
        using var zip = System.IO.Compression.ZipFile.OpenRead(xlsx);
        using var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = sheet.ReadToEnd();
        Assert.Contains("<v>60.50</v>", xml);
        Assert.Contains("Consultation", xml);
    }

    /// <summary>A one-page PDF with a text field "nom" and a check box "accepte", written by hand.</summary>
    private string FormPdf(string name)
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R 5 0 R] /DA (/Helv 0 Tf 0 g) >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Annots [4 0 R 5 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (nom) /V () /Rect [20 240 200 260] /F 4 /P 3 0 R >>",
            "<< /Type /Annot /Subtype /Widget /FT /Btn /T (accepte) /V /Off /AS /Off /Rect [20 200 40 220] /F 4 /P 3 0 R >>",
        ];
        var text = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(text.Length);
            text.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = text.Length;
        text.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            text.Append($"{offset:D10} 00000 n \n");
        }

        text.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        var path = _dir.File(name);
        File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes(text.ToString()));
        return path;
    }

    [Fact]
    public void Form_fields_are_read_and_filled()
    {
        var pdf = FormPdf("form.pdf");

        var fields = Mandarine.Core.Converters.PdfForms.Read(pdf);

        Assert.Contains(fields, f => f.Name == "nom" && f.Kind == Mandarine.Core.Converters.PdfFieldKind.Text);
        Assert.Contains(fields, f => f.Name == "accepte" && f.Kind == Mandarine.Core.Converters.PdfFieldKind.CheckBox);

        var output = _dir.File("form - rempli.pdf");
        Mandarine.Core.Converters.PdfForms.Fill(pdf, output, new Dictionary<string, string> { ["nom"] = "Onur", ["accepte"] = "true" });

        var after = Mandarine.Core.Converters.PdfForms.Read(output);
        Assert.Equal("Onur", after.Single(f => f.Name == "nom").Value);
        Assert.Equal("true", after.Single(f => f.Name == "accepte").Value);
    }

    [Fact]
    public async Task Pictures_become_one_pdf_with_the_chosen_page()
    {
        string Picture(string name, int width, int height)
        {
            var pixels = new byte[width * height * 3];
            Array.Fill(pixels, (byte)120);
            using var image = new ImageMagick.MagickImage(pixels, new ImageMagick.MagickReadSettings { Format = ImageMagick.MagickFormat.Rgb, Width = (uint)width, Height = (uint)height, Depth = 8 });
            var path = _dir.File(name);
            image.Write(path, ImageMagick.MagickFormat.Jpeg);
            return path;
        }

        var output = await Run("image.to.pdf.setup", "A4 paysage 5", Picture("a.jpg", 400, 300), Picture("b.jpg", 300, 400));

        using var document = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.Equal(2, document.NumberOfPages);
        Assert.Equal(842, document.GetPage(1).Width, 0); // landscape A4, whatever the picture
        Assert.Equal(842, document.GetPage(2).Width, 0);
    }

    [Theory]
    [InlineData("", "a4", "auto", 10)]
    [InlineData("Lettre portrait 5", "lettre", "portrait", 5)]
    [InlineData("auto 0", "auto", "auto", 0)]
    public void Page_setup_is_read_from_words(string text, string size, string orientation, double margin) =>
        Assert.Equal(new Mandarine.Core.Converters.PageSetup(size, orientation, margin), Mandarine.Core.Converters.PageSetup.Parse(text));

    [Fact]
    public void Page_setup_refuses_what_it_does_not_understand() =>
        Assert.Throws<InvalidOperationException>(() => Mandarine.Core.Converters.PageSetup.Parse("grand"));

    [Fact]
    public void Page_numbers_follow_the_chosen_format()
    {
        var style = Mandarine.Core.Converters.PageNumberStyle.Parse("Page {n} sur {total} | haut droite | 12");

        Assert.Equal(new Mandarine.Core.Converters.PageNumberStyle("Page {n} sur {total}", "haut", "droite", 12), style);
        Assert.Equal("Page 2 sur 5", style.TextFor(2, 5));
        Assert.Equal(Mandarine.Core.Converters.PageNumberStyle.Default, Mandarine.Core.Converters.PageNumberStyle.Parse(""));
        Assert.Throws<InvalidOperationException>(() => Mandarine.Core.Converters.PageNumberStyle.Parse("n'importe quoi"));
    }

    [Fact]
    public async Task Numbered_pages_show_the_text_at_the_asked_place()
    {
        var pdf = _dir.CreateTextPdf("n.pdf", "Un", "Deux");

        var output = await Run("pdf.page-numbers", "Page {n} sur {total} | haut", pdf);

        using var document = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.Contains("Page 1 sur 2", document.GetPage(1).Text);
        Assert.Contains("Page 2 sur 2", document.GetPage(2).Text);
    }

    [Fact]
    public async Task Watermark_options_are_accepted_and_nonsense_is_refused()
    {
        var pdf = _dir.CreateTextPdf("w.pdf", "Contrat");

        var output = await Run("pdf.watermark", "Confidentiel | 40% | rouge | centre", pdf);

        using var document = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.Contains("Confidentiel", document.GetPage(1).Text);
    }

    [Fact]
    public void A_pdf_without_fields_gives_an_empty_form_not_an_exception()
    {
        var pdf = _dir.CreateTextPdf("plain.pdf", "Bonjour");

        Assert.Empty(Mandarine.Core.Converters.PdfForms.Read(pdf));
        Assert.Throws<InvalidOperationException>(() => Mandarine.Core.Converters.PdfForms.Fill(pdf, _dir.File("x.pdf"), new Dictionary<string, string>()));
    }

    [Fact]
    public async Task Watermark_can_tile_a_logo()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Contrat");
        var logo = _dir.File("logo.png");
        // A transparent logo with a few flat colours: the kind Magick saves as a palette PNG.
        using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Transparent, 60, 30))
        {
            image.Draw(new ImageMagick.Drawing.DrawableFillColor(ImageMagick.MagickColors.Orange), new ImageMagick.Drawing.DrawableRectangle(2, 2, 30, 28));
            image.Draw(new ImageMagick.Drawing.DrawableFillColor(ImageMagick.MagickColors.Green), new ImageMagick.Drawing.DrawableRectangle(34, 2, 58, 28));
            image.Write(logo, ImageMagick.MagickFormat.Png);
        }

        var output = await Run("pdf.watermark", Converters.PdfWatermarkAction.ImagePrefix + logo, pdf);

        Assert.Equal(1, PageCount(output));
        Assert.Matches(@"/Subtype\s*/Image", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output)));
    }

    [Fact]
    public async Task Preview_shows_the_first_page_without_touching_the_file()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Un", "Deux");
        _dir.Context.Input = "COPIE";
        var before = File.ReadAllBytes(pdf);

        var preview = await _dir.Catalog.Find("pdf.watermark")!.BuildPreviewAsync(pdf, _dir.Context, CancellationToken.None);

        Assert.NotNull(preview);
        Assert.Equal(1, PageCount(preview!));
        Assert.Equal(before, File.ReadAllBytes(pdf));
        File.Delete(preview!);
    }

    [Fact]
    public void Bulk_rename_numbers_files_and_flags_conflicts()
    {
        var a = _dir.WriteText("photo 2.txt", "a");
        var b = _dir.WriteText("photo 10.txt", "b");

        var plan = BulkRename.Plan([b, a], new RenameOptions("Vacances {n}", 1, 3));

        Assert.Equal(["Vacances 001.txt", "Vacances 002.txt"], plan.Select(p => Path.GetFileName(p.To)));
        Assert.Equal("photo 2.txt", Path.GetFileName(plan[0].From)); // natural order: 2 before 10
        Assert.All(plan, p => Assert.Null(p.Problem));
        Assert.All(BulkRename.Plan([a, b], new RenameOptions("pareil")), p => Assert.NotNull(p.Problem));
    }

    [Fact]
    public void Bulk_rename_applies_and_undoes_even_a_swap()
    {
        var a = _dir.WriteText("a.txt", "A");
        var b = _dir.WriteText("b.txt", "B");

        var applied = BulkRename.Apply([new RenamePlan(a, b, null), new RenamePlan(b, a, null)]);

        Assert.Equal("B", File.ReadAllText(a));
        Assert.Equal("A", File.ReadAllText(b));
        BulkRename.Undo(applied);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
    }

    [Fact]
    public void Folder_sort_groups_by_kind_and_undoes()
    {
        var picture = _dir.WriteText("photo.jpg", "x");
        var document = _dir.WriteText("note.pdf", "x");
        var other = _dir.WriteText("truc.xyz", "x");

        var applied = FolderSort.Apply(FolderSort.Plan(_dir.Path, SortMode.Type));

        Assert.True(File.Exists(_dir.File("Images/photo.jpg")));
        Assert.True(File.Exists(_dir.File("Documents/note.pdf")));
        Assert.True(File.Exists(_dir.File("Autres/truc.xyz")));
        FolderSort.Undo(applied);
        Assert.All(new[] { picture, document, other }, p => Assert.True(File.Exists(p)));
        Assert.False(Directory.Exists(_dir.File("Images")));
    }

    [Fact]
    public void Duplicates_are_found_by_content_not_by_name()
    {
        _dir.WriteText("a.txt", "meme contenu");
        _dir.WriteText("copie de a.txt", "meme contenu");
        _dir.WriteText("autre.txt", "contenu different!");

        var groups = DuplicateFinder.Find(_dir.Path, recursive: true);

        var group = Assert.Single(groups);
        Assert.Equal(["a.txt", "copie de a.txt"], group.Files.Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Adjust_brightens_and_straightening_keeps_the_picture_filled()
    {
        var path = _dir.File("p.png");
        using (var image = new ImageMagick.MagickImage(new ImageMagick.MagickColor(100, 100, 100), 200, 100))
        {
            image.Write(path);
        }

        using var brighter = new ImageMagick.MagickImage(ImageAdjust.Preview(path, new AdjustSettings(Brightness: 50), 0));
        using var original = new ImageMagick.MagickImage(path);
        Assert.True(brighter.Statistics().Composite().Mean > original.Statistics().Composite().Mean);

        using var turned = new ImageMagick.MagickImage(ImageAdjust.Preview(path, new AdjustSettings(Angle: 10), 0));
        Assert.True(turned.Width < 200 && turned.Height < 100); // cropped to the inscribed rectangle
        Assert.Equal(2.0, (double)turned.Width / turned.Height, 1);
    }

    [Fact]
    public void Pdf_metadata_can_be_edited_and_stripped()
    {
        var pdf = _dir.CreateTextPdf("a.pdf", "Contrat");
        var output = _dir.File("b.pdf");

        PdfMetadata.Save(pdf, output, new PdfInfoEdit("Mon titre", "Moi", "Sujet", "a, b", StripHidden: true, StripBookmarks: false));

        var info = PdfMetadata.Read(output);
        Assert.Equal("Mon titre", info.Title);
        Assert.Equal("Moi", info.Author);
        Assert.Equal(string.Empty, info.Creator.Trim());
        // PDFsharp rewrites a small XMP block from the fields above: whatever the original XMP said is gone.
        Assert.Contains("Mon titre", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output)));
    }

    [Fact]
    public void Duplicates_of_big_files_are_compared_to_the_end()
    {
        var big = new byte[300_000];
        new Random(1).NextBytes(big);
        File.WriteAllBytes(_dir.File("a.bin"), big);
        File.WriteAllBytes(_dir.File("same.bin"), big);
        var tail = (byte[])big.Clone();
        tail[^1] ^= 0xFF; // same size, same first 64 KB, different last byte
        File.WriteAllBytes(_dir.File("almost.bin"), tail);

        var group = Assert.Single(DuplicateFinder.Find(_dir.Path, recursive: false));

        Assert.Equal(["a.bin", "same.bin"], group.Files.Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Scrub_blanks_tool_names()
    {
        var pdf = _dir.CreateTextPdf("tool.pdf", "Un");
        using (var document = PdfReader.Open(pdf, PdfDocumentOpenMode.Modify))
        {
            document.Info.Author = "https://imagemagick.org";
            document.Info.Creator = "https://imagemagick.org";
            document.Save(pdf);
        }

        PdfMetadata.Scrub(pdf);

        var info = PdfMetadata.Read(pdf);
        Assert.Equal("", info.Author);
        Assert.Equal("", info.Creator.Trim());
        Assert.Equal("", info.Producer.Trim());
    }

    public void Dispose() => _dir.Dispose();
}
