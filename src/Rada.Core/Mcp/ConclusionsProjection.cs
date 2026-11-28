using Rada.Core.Pages;

namespace Rada.Core.Mcp;

/// <summary>
/// The model's reading of speeches as get_model_conclusions answers it: never mixed with facts, always under the
/// warning, with the model, the prompt version, the agreement of the runs and the check of every quote.
/// </summary>
public static class ConclusionsProjection
{
    public const string Warning =
        "MODEL CONCLUSIONS, NOT FACTS. A local language model read these speeches; no person has measured the quality of its reading yet. "
        + "The claims are the model's words; only the quotes are the transcript's. A stance in a speech is not a vote. Say so whenever you use them.";

    public static IReadOnlyList<string> Labels { get; } = ["pro", "con", "conditional", "neutral", "unclear"];

    public static IReadOnlyList<string> Polarities { get; } = ["pro", "con"];

    /// <param name="stance">Only speeches with this stance label.</param>
    /// <param name="polarity">Only arguments of this polarity, and the speeches that have one.</param>
    public static ConclusionsAnswer Conclusions(
        BillPage page,
        string? stage,
        int? speakerRadaId,
        string? stance,
        string? polarity,
        IReadOnlyDictionary<string, object> filter,
        int from,
        McpDataInfo data)
    {
        var factions = McpTerms.FactionNames(page.Factions);
        var read = SpeechProjection.Candidates(page, null, null).Where(c => c.Speech.Analysis is { Status: "ok" }).ToList();
        var rows = SpeechProjection.Candidates(page, stage, speakerRadaId)
            .Where(c => c.Speech.Analysis is { Status: "ok" } a && (stance is null || a.Stance?.Label == stance))
            .Select(c => Row(c.Stage, c.Speech, c.Speech.Analysis!, polarity, factions))
            .Where(r => polarity is null || r.Arguments.Count > 0)
            .ToList();

        from = Math.Min(from, rows.Count);
        var count = McpBudget.Fit(rows, from, McpBudget.RowBytes - 1_500, McpBudget.MaxRows, r => McpBudget.Bytes(r, McpJson.Answers.SpeechConclusions));
        var analyses = read.Select(c => c.Speech.Analysis!).ToList();
        return new ConclusionsAnswer(
            Warning,
            [.. analyses.Select(a => a.Model).Distinct().Order(StringComparer.Ordinal)],
            [.. analyses.Select(a => a.PromptVersion).Distinct().Order(StringComparer.Ordinal)],
            filter,
            ["label", "target", "runs_agreeing"],
            ["claim (the model's words)", "quote (verbatim transcript)", "segment_id", "polarity", "quote_check"],
            [.. rows.Skip(from).Take(count)],
            rows.Count,
            read.Count,
            from,
            McpCursor.Next([from + count], [rows.Count]),
            Sources.SpeechLlm,
            data.Stamp);
    }

    private static SpeechConclusions Row(StagePage stage, SpeechPage speech, SpeechAnalysisPage analysis, string? polarity, IReadOnlyDictionary<int, string> factions) =>
        new(speech.SpeechId, stage.Date, stage.Stage, stage.Number, speech.Speaker.Name, McpTerms.FactionName(factions, speech.Speaker.FactionCode),
            analysis.Stance is { } s ? [s.Label, s.Target, $"{s.AgreementRuns}/{s.TotalRuns}"] : null,
            analysis.Stance?.Rationale,
            [.. analysis.Arguments
                .Where(a => polarity is null || a.Polarity == polarity)
                .Select(a => (IReadOnlyList<string>)[a.Claim, a.Quote, a.SegmentId, a.Polarity, a.Verification])]);
}
