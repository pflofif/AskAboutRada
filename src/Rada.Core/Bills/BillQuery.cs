using System.Text;

namespace Rada.Core.Bills;

/// <summary>
/// What text typed into a search box means: words of a title and, if it reads as one, a
/// registration number. «№ 5599», «5599-п3» and «5599-P3» all mean 5599-П3: the register writes
/// the resolution suffix with a capital Cyrillic П and the revision suffix with a lowercase д.
/// </summary>
public sealed record BillQuery(string Text, string? Number, string? FamilyKey)
{
    public static BillQuery Parse(string? text)
    {
        var trimmed = string.Join(' ', (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var number = BillNumber.Parse(NumberForm(trimmed));
        return new BillQuery(trimmed, number?.Value, number?.FamilyKey);
    }

    private static string NumberForm(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.TrimStart('№', '#').Replace("No.", "", StringComparison.OrdinalIgnoreCase))
        {
            builder.Append(c switch
            {
                ' ' => "",
                'п' or 'P' or 'p' => "П",
                'Д' or 'D' or 'd' => "д",
                '–' or '—' => "-",
                _ => c.ToString(),
            });
        }

        return builder.ToString();
    }
}
