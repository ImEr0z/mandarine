using System.Text.RegularExpressions;
using Mandarine.Core.Converters;

namespace Mandarine.Core;

/// <summary>A line of recognized text: its words, each with its box (any unit, as long as all share it).</summary>
public sealed record OcrLine(IReadOnlyList<OcrWord> Words);

/// <summary>What the detection looks for; the user picks the kinds.</summary>
[Flags]
public enum PersonalKind
{
    Identity = 1,
    Email = 2,
    Numbers = 4,
    Dates = 8,
    Address = 16,
    Names = 32,
    All = Identity | Email | Numbers | Dates | Address | Names,
}

/// <summary>A rectangle to hide, in the unit of the recognized words.</summary>
public readonly record struct PersonalZone(double X, double Y, double Width, double Height);

/// <summary>
/// Finds what looks personal in recognized text: e-mail, phone and long numbers, dates, IBAN, the two machine lines of an
/// ID card or passport and, on an identity document, what follows labels such as name, birth or address.
/// It is a heuristic: the user reviews the zones before saving.
/// </summary>
public static partial class PersonalData
{
    [GeneratedRegex(@"carte\s+nationale|identit|passeport|passport|permis\s+de\s+conduire|driving\s+licen|titre\s+de\s+s[ée]jour|residence\s+permit|r[ée]publique", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentTitle();

    [GeneratedRegex(@"^(nom|noms|pr[ée]noms?|pr[ée]nom\(s\)|surname|given|names?|n[ée]\(?e?\)?|naissance|birth|adresse|address|domicile|lieu|nationalit[ée]|nationality|n°|no|num[ée]ro|number|taille|height)\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex Label();

    [GeneratedRegex(@"^[\d.\-/+()]+$")]
    private static partial Regex NumberPart();

    [GeneratedRegex(@"^\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}$")]
    private static partial Regex NumericDate();

    [GeneratedRegex(@"^[A-Z]{2}\d{2}[A-Z0-9]{8,}$")]
    private static partial Regex Iban();

    [GeneratedRegex(@"^(janv|f[ée]vr?|mars|avr|mai|juin|juil|ao[uû]t?|sept?|oct|nov|d[ée]c|jan|feb|mar|apr|may|jun|jul|aug|dec)[a-zéû]*\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex Month();

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex PostalCode();

    [GeneratedRegex(@"^(rue|avenue|av\.?|boulevard|bd\.?|chemin|impasse|all[ée]e|place|route|quai|cours|square|r[ée]sidence)$", RegexOptions.IgnoreCase)]
    private static partial Regex StreetWord();

    [GeneratedRegex(@"^(m\.?|mme\.?|mlle\.?|monsieur|madame|mademoiselle|dr\.?|docteur|pr\.?|mr\.?|mrs\.?|ms\.?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Civility();

    [GeneratedRegex(@"^(patient|patiente|assur[ée]e?|client|cliente|destinataire|titulaire|nom|pr[ée]noms?|b[ée]n[ée]ficiaire)\s*:?$", RegexOptions.IgnoreCase)]
    private static partial Regex PersonLabel();

    public static IReadOnlyList<PersonalZone> Find(IReadOnlyList<OcrLine> lines) => Find(lines, PersonalKind.All);

    public static IReadOnlyList<PersonalZone> Find(IReadOnlyList<OcrLine> lines, PersonalKind kinds)
    {
        var isDocument = lines.Any(l => DocumentTitle().IsMatch(Join(l)) || IsMrz(l));
        var zones = new List<PersonalZone>();
        for (var i = 0; i < lines.Count; i++)
        {
            var words = lines[i].Words;
            var texts = words.Select(x => x.Text.Trim()).ToArray();
            var hit = new bool[words.Count];

            void Mark(PersonalKind kind, int from, int count)
            {
                if ((kinds & kind) != 0 && count > 0)
                {
                    Array.Fill(hit, true, from, Math.Min(count, hit.Length - from));
                }
            }

            if (IsMrz(lines[i]))
            {
                Mark(PersonalKind.Identity, 0, words.Count);
            }

            for (var w = 0; w < words.Count; w++)
            {
                if (texts[w].Contains('@'))
                {
                    Mark(PersonalKind.Email, w, 1);
                }
                else if (Iban().IsMatch(texts[w]))
                {
                    Mark(PersonalKind.Numbers, w, 1);
                }
                else if (isDocument && IsCode(texts[w]))
                {
                    Mark(PersonalKind.Identity, w, 1);
                }
            }

            // A run of number-like words ("06 12 34 56 78", "12/05/1990") with enough digits is a phone, a date, a number.
            for (var w = 0; w < words.Count; w++)
            {
                if (!NumberPart().IsMatch(texts[w]))
                {
                    continue;
                }

                var end = w;
                var digits = 0;
                while (end < words.Count && NumberPart().IsMatch(texts[end]))
                {
                    digits += texts[end].Count(char.IsDigit);
                    end++;
                }

                if (digits >= 6)
                {
                    Mark(end - w == 1 && NumericDate().IsMatch(texts[w]) ? PersonalKind.Dates : PersonalKind.Numbers, w, end - w);
                }

                w = end - 1;
            }

            for (var w = 0; w < words.Count; w++)
            {
                // "14 novembre 1998": day, month name, year.
                if (w + 1 < words.Count && texts[w].Length is 1 or 2 && texts[w].All(char.IsDigit) && Month().IsMatch(texts[w + 1]))
                {
                    var year = w + 2 < words.Count && texts[w + 2].Length == 4 && texts[w + 2].All(char.IsDigit);
                    Mark(PersonalKind.Dates, w, year ? 3 : 2);
                }

                // A postal code and the city after it, "91022 EVRY".
                if (PostalCode().IsMatch(texts[w]) && w + 1 < words.Count && char.IsUpper(texts[w + 1][0]))
                {
                    var end = w + 1;
                    while (end + 1 < words.Count && char.IsUpper(texts[end + 1][0]))
                    {
                        end++;
                    }

                    Mark(PersonalKind.Address, w, end - w + 1);
                }

                // A street line, "8 RUE DU BELVEDERE": a number then a street word; the whole line is hidden.
                if (w + 1 < words.Count && texts[w].All(char.IsDigit) && texts[w].Length <= 4 && StreetWord().IsMatch(texts[w + 1]))
                {
                    Mark(PersonalKind.Address, w, words.Count - w);
                }

                // Civility followed by a name, "M. DUPONT Jean".
                if (Civility().IsMatch(texts[w]) && w + 1 < words.Count && char.IsUpper(texts[w + 1][0]))
                {
                    var end = w + 1;
                    while (end + 1 < words.Count && end - w < 3 && char.IsUpper(texts[end + 1][0]))
                    {
                        end++;
                    }

                    Mark(PersonalKind.Names, w + 1, end - w);
                }
            }

            // "Patient : PALAU Onur": what follows a label that introduces a person (the colon keeps "Nom du produit" out).
            for (var w = 0; w < words.Count - 1; w++)
            {
                var colonAfter = texts[w + 1] == ":" && w + 2 < words.Count;
                if (PersonLabel().IsMatch(texts[w]) && (texts[w].EndsWith(':') || colonAfter))
                {
                    var from = colonAfter ? w + 2 : w + 1;
                    Mark(PersonalKind.Names, from, words.Count - from);
                    break;
                }
            }

            if (isDocument)
            {
                var label = Array.FindLastIndex(texts, x => Label().IsMatch(x));
                if (label >= 0 && (kinds & PersonalKind.Identity) != 0)
                {
                    if (label < words.Count - 1)
                    {
                        Mark(PersonalKind.Identity, label + 1, words.Count - label - 1);
                    }
                    else if (i + 1 < lines.Count && !lines[i + 1].Words.Any(x => Label().IsMatch(x.Text.Trim())))
                    {
                        zones.Add(Union(lines[i + 1].Words));
                    }
                }
            }

            for (var w = 0; w < words.Count; w++)
            {
                if (!hit[w])
                {
                    continue;
                }

                var end = w;
                while (end + 1 < words.Count && hit[end + 1])
                {
                    end++;
                }

                zones.Add(Union(words.Skip(w).Take(end - w + 1)));
                w = end;
            }
        }

        return zones;
    }

    private static string Join(OcrLine line) => string.Join(' ', line.Words.Select(w => w.Text));

    /// <summary>The machine-readable lines of an ID or passport: capitals, digits and many "&lt;".</summary>
    private static bool IsMrz(OcrLine line)
    {
        var text = string.Concat(line.Words.Select(w => w.Text));
        return text.Length >= 20 && text.Count(c => c == '<') >= 2 && text.All(c => c is '<' or (>= 'A' and <= 'Z') or (>= '0' and <= '9'));
    }

    /// <summary>Document numbers mix letters and digits ("X4RTBPFQ4").</summary>
    private static bool IsCode(string text) =>
        text.Length >= 7 && text.Any(char.IsDigit) && text.Any(char.IsLetter) && text.All(char.IsLetterOrDigit);

    private static PersonalZone Union(IEnumerable<OcrWord> words)
    {
        var list = words.ToList();
        var left = list.Min(w => w.X);
        var top = list.Min(w => w.Y);
        var right = list.Max(w => w.X + w.Width);
        var bottom = list.Max(w => w.Y + w.Height);
        var pad = (bottom - top) * 0.15;
        return new PersonalZone(left - pad, top - pad, right - left + 2 * pad, bottom - top + 2 * pad);
    }
}
