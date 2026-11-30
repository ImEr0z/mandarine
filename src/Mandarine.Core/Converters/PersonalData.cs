using System.Text.RegularExpressions;
using Mandarine.Core.Converters;

namespace Mandarine.Core;

/// <summary>A line of recognized text: its words, each with its box (any unit, as long as all share it).</summary>
public sealed record OcrLine(IReadOnlyList<OcrWord> Words);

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

    [GeneratedRegex(@"^[A-Z]{2}\d{2}[A-Z0-9]{8,}$")]
    private static partial Regex Iban();

    public static IReadOnlyList<PersonalZone> Find(IReadOnlyList<OcrLine> lines)
    {
        var isDocument = lines.Any(l => DocumentTitle().IsMatch(Join(l)) || IsMrz(l));
        var zones = new List<PersonalZone>();
        for (var i = 0; i < lines.Count; i++)
        {
            var words = lines[i].Words;
            var hit = new bool[words.Count];
            if (IsMrz(lines[i]))
            {
                Array.Fill(hit, true);
            }

            for (var w = 0; w < words.Count; w++)
            {
                var text = words[w].Text.Trim();
                if (text.Contains('@') || Iban().IsMatch(text) || (isDocument && IsCode(text)))
                {
                    hit[w] = true;
                }
            }

            // A run of number-like words ("06 12 34 56 78", "12/05/1990") with enough digits is a phone, a date, a number.
            for (var w = 0; w < words.Count; w++)
            {
                if (!NumberPart().IsMatch(words[w].Text.Trim()))
                {
                    continue;
                }

                var end = w;
                var digits = 0;
                while (end < words.Count && NumberPart().IsMatch(words[end].Text.Trim()))
                {
                    digits += words[end].Text.Count(char.IsDigit);
                    end++;
                }

                if (digits >= 6)
                {
                    Array.Fill(hit, true, w, end - w);
                }

                w = end - 1;
            }

            if (isDocument)
            {
                var label = Array.FindLastIndex(words.Select(x => x.Text.Trim()).ToArray(), x => Label().IsMatch(x));
                if (label >= 0)
                {
                    if (label < words.Count - 1)
                    {
                        Array.Fill(hit, true, label + 1, words.Count - label - 1);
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
