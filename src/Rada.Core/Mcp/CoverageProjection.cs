namespace Rada.Core.Mcp;

/// <summary>What get_coverage says about the data: sources, period, counts, rules, licences, how to report an error.</summary>
public static class CoverageProjection
{
    public const string ReportErrors = "https://github.com/pflofif/AskAboutRada/issues (cite the segment_id or vote_event_id)";

    /// <summary>The model's conclusions on the pages.</summary>
    /// <param name="Models">The models whose analyses the pages show.</param>
    /// <param name="Speeches">Speeches with a valid analysis.</param>
    /// <param name="Bills">Bill families with at least one.</param>
    public sealed record AnalysisCounts(IReadOnlyList<string> Models, int Speeches, int Bills);

    public static CoverageAnswer Coverage(McpDataInfo data, IReadOnlyDictionary<string, int> counts, AnalysisCounts analyses, bool conclusionsServed) =>
        new(
            data.PipelineVersion,
            data.Stamp.BuiltAt,
            data.Snapshots,
            [data.TranscriptsFrom, data.TranscriptsTo],
            [data.VotesFrom, data.VotesTo],
            9,
            counts,
            new Dictionary<string, string>
            {
                ["faction"] = "the official membership at the moment of a speech or vote (the Rada's faction transitions file), "
                    + "never the faction code the portal writes in each roll-call file, which is wrong for 13% of votes before 2023-11",
                ["times"] = "Kyiv local time, no offset",
                ["against_faction_majority"] = McpTerms.FactionMajorityRule,
                ["for_means"] = "what a vote \"for\" meant: on a resolution to cancel an adoption or a rejection it is a vote against the bill",
                ["quotes"] = "every text is the transcript's own, verbatim, with the segment_id of its paragraph",
            },
            new ModelConclusionsCoverage(
                conclusionsServed,
                "A local language model's reading of speeches (stance on the bill, arguments with verbatim quotes), not facts",
                analyses.Models,
                analyses.Speeches,
                analyses.Bills,
                MeasuredByAPerson: false,
                conclusionsServed ? null : "Not served by this server until a person has measured their quality on a gold set."),
            new Dictionary<string, string>
            {
                ["parlamint"] = "CC BY 4.0: ParlaMint-UA" + (data.ParlaMintEdition is null ? "" : " " + data.ParlaMintEdition) + ", CLARIN.SI, http://hdl.handle.net/11356/1900",
                ["rada"] = "Verkhovna Rada of Ukraine open data, https://data.rada.gov.ua",
            },
            ReportErrors,
            data.Stamp);
}
