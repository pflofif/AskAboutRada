using System.Buffers;
using System.Globalization;

namespace Rada.Core.Factions;

/// <summary>
/// Short labels for factions, by one rule for all of them: the part of the official name in quotes,
/// in sentence case when the source writes it in capitals. «Фракція політичної партії "СЛУГА НАРОДУ"»
/// → «Слуга народу»; «Позафракційні» has no quotes and stays as it is.
/// </summary>
public static class FactionNames
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    private static readonly SearchValues<char> Quotes = SearchValues.Create("\"«»„“”");

    public static string ShortName(string officialName)
    {
        // From the first to the last quote: «Депутатська група "Партія "За майбутнє"» has unbalanced quotes.
        var first = officialName.AsSpan().IndexOfAny(Quotes);
        var last = officialName.AsSpan().LastIndexOfAny(Quotes);
        var inner = first >= 0 && last > first ? officialName[(first + 1)..last] : officialName;
        var label = string.Join(' ', inner.Split(['"', '«', '»', '„', '“', '”'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

        return label.Length == 0 || label.Any(char.IsLower)
            ? label
            : char.ToUpper(label[0], Uk) + label[1..].ToLower(Uk);
    }
}
