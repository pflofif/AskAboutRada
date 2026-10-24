using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rada.Core.Names;

/// <summary>
/// Matches a person across sources by surname and initials.
/// The Rada chronology writes speakers as "Разумков Д.О.", ParlaMint stores full names;
/// both reduce to the same key, e.g. "разумков|до".
/// </summary>
public static partial class ShortNameKey
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    private const string Apostrophes = "'’ʼ`‘";

    /// <summary>Key from a full name split into parts. The patronymic may be missing (e.g. Мустафа Джемілєв).</summary>
    public static string FromParts(string surname, string forename, string? patronymic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(surname);
        ArgumentException.ThrowIfNullOrWhiteSpace(forename);

        var initials = FirstLetter(forename) + (string.IsNullOrWhiteSpace(patronymic) ? "" : FirstLetter(patronymic));
        return $"{NormalizeWord(surname)}|{initials}";
    }

    /// <summary>
    /// Key from a short name such as "Разумков Д.О.", "РАЗУМКОВ Д. О." or "Климпуш-Цинцадзе І.О.".
    /// Returns <c>null</c> when the text is not a surname followed by one or two initials.
    /// </summary>
    public static string? FromShortName(string? shortName)
    {
        if (string.IsNullOrWhiteSpace(shortName))
        {
            return null;
        }

        var match = ShortNamePattern().Match(shortName);
        if (!match.Success)
        {
            return null;
        }

        var initials = match.Groups["first"].Value + match.Groups["second"].Value;
        return $"{NormalizeWord(match.Groups["surname"].Value)}|{initials.ToLower(Uk)}";
    }

    /// <summary>Lower-cases and unifies apostrophes; drops everything except letters, apostrophe and hyphen.</summary>
    public static string NormalizeWord(string word)
    {
        var builder = new StringBuilder(word.Length);
        foreach (var c in word.ToLower(Uk))
        {
            // Apostrophes first: U+02BC, the recommended Ukrainian apostrophe, is a modifier *letter* for char.IsLetter.
            if (Apostrophes.Contains(c))
            {
                builder.Append('\'');
            }
            else if (char.IsLetter(c) || c == '-')
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string FirstLetter(string word)
    {
        var normalized = NormalizeWord(word);
        return normalized.Length == 0 ? "" : normalized[..1];
    }

    [GeneratedRegex(@"^\s*(?<surname>[\p{L}'’ʼ`‘\-]+)\s+(?<first>\p{L})\.?\s*(?:(?<second>\p{L})\.?)?\s*$")]
    private static partial Regex ShortNamePattern();
}
