using Mandarine.Core;
using Mandarine.Core.Converters;

namespace Mandarine.Core.Tests;

public class PersonalDataTests
{
    private static OcrLine Line(double y, params string[] words) =>
        new(words.Select((w, i) => new OcrWord(w, i * 50, y, 40, 10)).ToList());

    [Fact]
    public void Contact_details_are_found_in_plain_text()
    {
        var zones = PersonalData.Find([
            Line(0, "Bonjour", "Paul"),
            Line(20, "Tel", "06", "12", "34", "56", "78"),
            Line(40, "Mail", "paul@example.com"),
            Line(60, "Total", "12,50")]);

        Assert.Equal(2, zones.Count);
        Assert.True(zones[0].Y < 20 && zones[0].Y > 10); // the phone line, not the greeting
    }

    [Fact]
    public void Identity_document_values_after_labels_and_the_machine_lines_are_found()
    {
        var zones = PersonalData.Find([
            Line(0, "CARTE", "NATIONALE", "D'IDENTITE"),
            Line(20, "Nom:", "DUPONT"),
            Line(40, "Prénom"),
            Line(60, "JEAN"),
            Line(80, "IDFRADUPONT<<<<<<<<<<<<<<<<<<<<<<<<")]);

        Assert.Equal(3, zones.Count);
    }

    [Fact]
    public void Plain_pages_without_personal_data_give_nothing()
    {
        Assert.Empty(PersonalData.Find([Line(0, "Nom", "du", "produit"), Line(20, "Page", "3")]));
    }
}
