using System.Globalization;

namespace Rada.Core.ParlaMint;

/// <summary>TEI dates in ParlaMint come as "2021-07-01", "2021-07-01T14:16:37" or just a year, "2014".</summary>
public static class TeiDate
{
    /// <summary>
    /// Parses a TEI date. A bare year opens a period on 1 January and closes it on 31 December,
    /// so a year-precision bound never claims more than the source says.
    /// </summary>
    public static DateOnly? Parse(string? value, bool endOfPeriod = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.Length >= 10 && DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        if (value.Length == 4 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return endOfPeriod ? new DateOnly(year, 12, 31) : new DateOnly(year, 1, 1);
        }

        return null;
    }
}
