using System.Text.RegularExpressions;

namespace Rada.Core.Bills;

public enum BillRole
{
    /// <summary><c>5599</c>, <c>1234а</c>.</summary>
    Main,

    /// <summary><c>5599-1</c>, <c>2178-10</c>.</summary>
    Alternative,

    /// <summary><c>5599-д</c>: the committee's revised text.</summary>
    Revised,

    /// <summary>
    /// A resolution about the bill: <c>5599/П</c> (adopt as a basis / reject), <c>5599-П3</c>
    /// (cancel the adoption decision), <c>5599-1/П</c>, <c>5599-д-П2</c>.
    /// </summary>
    Resolution,
}

/// <summary>
/// A registration number split into its family (the bill and everything registered around it)
/// and the member's role in that family.
/// </summary>
public sealed partial record BillNumber(string Value, string FamilyKey, BillRole Role)
{
    public static BillNumber? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        var match = Pattern().Match(trimmed);

        // The agenda writes "0" for items that are not bills.
        if (!match.Success || match.Groups["family"].Value == "0")
        {
            return null;
        }

        // The last component decides: 1182-1-д is a revised alternative, 11416-д-1 an alternative to the revised text.
        var rest = match.Groups["rest"].Value;
        var role = rest switch
        {
            "" => BillRole.Main,
            _ when rest.Contains('П', StringComparison.Ordinal) => BillRole.Resolution,
            _ when !VersionSuffix().IsMatch(rest) => (BillRole?)null,
            _ when rest.EndsWith("-д", StringComparison.Ordinal) => BillRole.Revised,
            _ => BillRole.Alternative,
        };

        return role is null ? null : new BillNumber(trimmed, match.Groups["family"].Value, role.Value);
    }

    [GeneratedRegex(@"^(?<family>\d+[а-яіїєґ]?)(?<rest>.*)$")]
    private static partial Regex Pattern();

    [GeneratedRegex(@"^(-(\d+|д))+$")]
    private static partial Regex VersionSuffix();
}
