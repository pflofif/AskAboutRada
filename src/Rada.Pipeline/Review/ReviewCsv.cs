using System.Text;

namespace Rada.Pipeline.Review;

/// <summary>CSV reports for manual checking (<c>data/review/</c> by default); UTF-8 with BOM so spreadsheets read Cyrillic.</summary>
public static class ReviewCsv
{
    /// <summary>The default report directory for a data directory.</summary>
    public static DirectoryInfo DefaultDirectory(DirectoryInfo dataDirectory) => new(Path.Combine(dataDirectory.FullName, "review"));

    public static async Task<string> WriteAsync(
        DirectoryInfo reviewDirectory,
        string fileName,
        IReadOnlyList<string> header,
        IEnumerable<IReadOnlyList<object?>> rows,
        CancellationToken cancellationToken)
    {
        reviewDirectory.Create();
        var path = Path.Combine(reviewDirectory.FullName, fileName);
        await using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteLineAsync(Line(header));
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(Line(row));
        }

        return path;
    }

    private static string Line(IEnumerable<object?> values) => string.Join(',', values.Select(Escape));

    private static string Escape(object? value)
    {
        // The invariant culture writes dates month first (07/01/2021); ISO 8601 sorts and reads unambiguously.
        var text = value switch
        {
            DateOnly date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            DateTime time => time.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
        };
        return text.AsSpan().IndexOfAny(",\"\n\r") >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }
}
