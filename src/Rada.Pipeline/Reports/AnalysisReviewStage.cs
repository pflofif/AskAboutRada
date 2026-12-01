using Microsoft.Extensions.Logging;
using Rada.Data.Analysis;
using Rada.Data.Reports;
using Rada.Pipeline.Analysis;
using Rada.Pipeline.Review;

namespace Rada.Pipeline.Reports;

/// <summary>
/// <c>export-review</c> (design M3 §14): a CSV for a person to judge the analysis of a few bill families under one
/// configuration — one row per speech with its full text, the stance and the arguments of the representative run, and
/// empty columns for the verdict. Written to <c>eval/review/</c> and never overwritten: it may already hold verdicts.
/// </summary>
public sealed partial class AnalysisReviewStage(AnalysisReviewStore store, ILogger<AnalysisReviewStage> logger)
{
    /// <summary>The representative run gives at most three arguments (prompt v1).</summary>
    public const int MaxArguments = 3;

    /// <summary>The columns a person fills in; every other column comes from the database.</summary>
    public static IReadOnlyList<string> VerdictColumns { get; } =
        ["correct_label", "correct_target", .. Enumerable.Range(1, MaxArguments).Select(n => $"arg{n}_faithful"), "gross_error", "note"];

    public static IReadOnlyList<string> Header { get; } =
    [
        "speech_id", "date", "speaker", "number", "stage", "speech_type", "amendment_no", "words",
        "label", "target", "agreement", "rationale",
        .. Enumerable.Range(1, MaxArguments).SelectMany(n => new[] { $"arg{n}_polarity", $"arg{n}_claim", $"arg{n}_quote", $"arg{n}_check" }),
        "text", "site_path", "source_url",
        .. VerdictColumns,
    ];

    /// <summary>
    /// The verdict columns of a blind review: a person labels stance and target first, without the model's conclusion
    /// in sight (manual review, "Dev set and the number for the report").
    /// </summary>
    public static IReadOnlyList<string> BlindVerdictColumns { get; } = ["correct_label", "correct_target", "note"];

    /// <summary>
    /// The same speeches with none of the model's columns. <c>site_path</c> is left out too: the demo profile shows the
    /// model's conclusions on the speech page.
    /// </summary>
    public static IReadOnlyList<string> BlindHeader { get; } =
    [
        "speech_id", "date", "speaker", "number", "stage", "speech_type", "amendment_no", "words", "text", "source_url",
        .. BlindVerdictColumns,
    ];

    /// <returns>The path of the file, written now or kept from before.</returns>
    public async Task<string> RunAsync(
        AnalysisConfiguration configuration, IReadOnlyCollection<string> families, DirectoryInfo directory, CancellationToken cancellationToken,
        bool blind = false)
    {
        var fileName = $"{string.Join('-', families)}-{AnalysisConfigurations.FileStem(configuration)}{(blind ? "-blind" : "")}.csv";
        var path = Path.Combine(directory.FullName, fileName);
        if (File.Exists(path))
        {
            LogKept(logger, path);
            return path;
        }

        var speeches = await store.ReadAsync(configuration, families, cancellationToken);
        Func<ReviewSpeech, IReadOnlyList<object?>> row = blind ? BlindRow : Row;
        await ReviewCsv.WriteAsync(directory, fileName, blind ? BlindHeader : Header, speeches.Select(row), cancellationToken);
        LogWritten(logger, path, speeches.Count);
        return path;
    }

    private static IReadOnlyList<object?> BlindRow(ReviewSpeech s) =>
    [
        s.SpeechId, s.Date, s.Speaker, s.Number ?? s.FamilyKey, s.Stage, s.SpeechType, s.AmendmentNo > 0 ? s.AmendmentNo : null, s.Words,
        string.Join("\n\n", s.Paragraphs), s.SourceUrl,
        .. BlindVerdictColumns.Select(_ => (object?)null),
    ];

    private static IReadOnlyList<object?> Row(ReviewSpeech s) =>
    [
        s.SpeechId, s.Date, s.Speaker, s.Number ?? s.FamilyKey, s.Stage, s.SpeechType, s.AmendmentNo > 0 ? s.AmendmentNo : null, s.Words,
        s.Label ?? s.Status, s.Target, s.TotalRuns > 0 ? $"{s.AgreementRuns}/{s.TotalRuns}" : null, s.Rationale,
        .. Enumerable.Range(0, MaxArguments).SelectMany(i => i < s.Arguments.Count ? Argument(s.Arguments[i]) : [null, null, null, null]),
        string.Join("\n\n", s.Paragraphs), $"/speeches/{s.SpeechId}", s.SourceUrl,
        .. VerdictColumns.Select(_ => (object?)null),
    ];

    private static object?[] Argument(ReviewArgument a) => [a.Polarity, a.Claim, a.Quote ?? a.QuoteModel, Check(a)];

    /// <summary>exact, snapped, exact (relocated) or rejected: not_found.</summary>
    public static string Check(ReviewArgument a) =>
        a.Verification + (a.Note is { } note ? $" ({note})" : "") + (a.Reason is { } reason ? $": {reason}" : "");

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote {Path} ({Speeches} speeches to review)")]
    private static partial void LogWritten(ILogger logger, string path, int speeches);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Path} exists and may hold verdicts; not overwritten")]
    private static partial void LogKept(ILogger logger, string path);
}
