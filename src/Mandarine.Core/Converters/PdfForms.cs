using PdfSharp.Pdf;
using PdfSharp.Pdf.AcroForms;
using PdfSharp.Pdf.IO;

namespace Mandarine.Core.Converters;

public enum PdfFieldKind
{
    Text,
    CheckBox,
    Choice,
}

/// <param name="Name">Full name of the field in the form.</param>
/// <param name="Value">Current value: text, "true"/"false" for a box, the chosen option for a choice.</param>
/// <param name="Options">The options of a choice (drop-down, list, radio buttons); empty otherwise.</param>
public sealed record PdfFormField(string Name, PdfFieldKind Kind, string Value, IReadOnlyList<string> Options);

/// <summary>Reads the fields of a PDF form (AcroForm) and writes a copy with them filled in.</summary>
public static class PdfForms
{
    public static IReadOnlyList<PdfFormField> Read(string path)
    {
        PdfTools.InitFonts(); // PDFsharp builds a font for each text field it reads
        using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var result = new List<PdfFormField>();
        // PDFsharp throws when asked for the form of a PDF that has none: look in the catalog first.
        if (!document.Internals.Catalog.Elements.ContainsKey("/AcroForm") || document.AcroForm is not { } form)
        {
            return result;
        }

        foreach (var name in form.Fields.Names)
        {
            switch (form.Fields[name])
            {
                case PdfTextField text:
                    result.Add(new PdfFormField(name, PdfFieldKind.Text, text.Text ?? string.Empty, []));
                    break;
                case PdfCheckBoxField box:
                    result.Add(new PdfFormField(name, PdfFieldKind.CheckBox, box.Checked ? "true" : "false", []));
                    break;
                case PdfComboBoxField combo:
                    result.Add(new PdfFormField(name, PdfFieldKind.Choice, combo.Value?.ToString() ?? string.Empty, Options(combo)));
                    break;
                case PdfListBoxField list:
                    result.Add(new PdfFormField(name, PdfFieldKind.Choice, list.Value?.ToString() ?? string.Empty, Options(list)));
                    break;
            }
        }

        return result;
    }

    private static IReadOnlyList<string> Options(PdfChoiceField field)
    {
        var options = new List<string>();
        if (field.Elements.GetArray("/Opt") is { } array)
        {
            foreach (var item in array.Elements)
            {
                options.Add(item switch
                {
                    PdfString text => text.Value,
                    PdfArray pair when pair.Elements.Count > 1 && pair.Elements[1] is PdfString label => label.Value,
                    PdfArray pair when pair.Elements.Count > 0 && pair.Elements[0] is PdfString first => first.Value,
                    _ => item.ToString() ?? string.Empty,
                });
            }
        }

        return options;
    }

    /// <summary>Writes <paramref name="output"/> with the given values (by field name); fields not named keep what they have.</summary>
    public static void Fill(string input, string output, IReadOnlyDictionary<string, string> values)
    {
        PdfTools.InitFonts(); // PDFsharp draws the new text of a field with a Windows font
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        if (!document.Internals.Catalog.Elements.ContainsKey("/AcroForm") || document.AcroForm is not { } form)
        {
            throw new InvalidOperationException("Ce PDF n'a pas de champs à remplir.");
        }

        foreach (var name in form.Fields.Names)
        {
            if (!values.TryGetValue(name, out var value))
            {
                continue;
            }

            switch (form.Fields[name])
            {
                case PdfTextField text:
                    text.Text = value;
                    break;
                case PdfCheckBoxField box:
                    // The "on" name is the one of the field's own appearance ("Yes", "On", "1"...); the library's setter fails when there is none.
                    var on = box.Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N")?.Elements.Keys.FirstOrDefault(k => k != "/Off") ?? "/Yes";
                    box.Elements.SetName("/V", value == "true" ? on : "/Off");
                    box.Elements.SetName("/AS", value == "true" ? on : "/Off");
                    break;
                case PdfComboBoxField combo:
                    combo.Value = new PdfString(value);
                    break;
                case PdfListBoxField list:
                    list.Value = new PdfString(value);
                    break;
            }
        }

        // The viewer redraws every field from its value: PDFsharp does not draw the new texts itself.
        form.Elements.SetBoolean("/NeedAppearances", true);
        document.Save(output);
        PdfMetadata.Scrub(output);
    }
}
