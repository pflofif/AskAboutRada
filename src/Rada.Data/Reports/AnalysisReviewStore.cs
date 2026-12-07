using Microsoft.EntityFrameworkCore;
using Rada.Data.Analysis;

namespace Rada.Data.Reports;

/// <summary>An argument of the representative run, as the model gave it and as the check left it.</summary>
/// <param name="Quote">The verbatim span of the speech; null when the quote was rejected.</param>
/// <param name="Note">trimmed, relocated or both; null otherwise.</param>
public sealed record ReviewArgument(
    string Polarity, string Claim, string QuoteModel, string? Quote, string Verification, string? Reason, string? Note);

/// <summary>
/// A speech the configuration analysed, with what a person needs to judge the analysis: the full text, the stance and
/// the arguments of the representative run. A speech whose every run was invalid has <see cref="Status"/> invalid and
/// no stance.
/// </summary>
/// <param name="Paragraphs"><c>segments.text</c> in the order of the speech.</param>
/// <param name="SourceUrl">The official transcript of the sitting.</param>
public sealed record ReviewSpeech(
    string SpeechId, DateOnly Date, string Speaker, string FamilyKey, string? Number, string Stage, string SpeechType, int AmendmentNo, int Words,
    string Status, string? Label, string? Target, int AgreementRuns, int TotalRuns, string? Rationale,
    IReadOnlyList<ReviewArgument> Arguments, IReadOnlyList<string> Paragraphs, string? SourceUrl);

/// <summary>
/// Reads the analysis of speeches for people to check (<c>export-review</c>) and for the examples of the analysis report.
/// A stance counts only while the speech text is the one its run read, as on the pages.
/// </summary>
public sealed class AnalysisReviewStore(IDbContextFactory<RadaDbContext> contexts)
{
    private sealed record SpeechRow(
        string SpeechId, DateOnly DebateDate, string FullName, string FamilyKey, string? Number, string Stage, string SpeechType, int AmendmentNo,
        int Words, string? Label, string? Target, short? AgreementRuns, short? TotalRuns, string? Rationale, long? RunId, string[] Paragraphs,
        string? SourceUrl);

    /// <summary>Speeches of the families with a stance or only invalid runs under the configuration, in the order they were made.</summary>
    /// <param name="families">Family keys; null for every family the configuration has runs in.</param>
    public async Task<IReadOnlyList<ReviewSpeech>> ReadAsync(
        AnalysisConfiguration configuration, IReadOnlyCollection<string>? families, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var familyFilter = families?.ToArray();
        var (model, promptHash, settingsHash) = (configuration.Model, configuration.PromptHash, configuration.SettingsHash);

        // The paragraphs in the order of the speech (unnest ... WITH ORDINALITY) and a stance only while the text is the
        // one its run read: SQL that LINQ cannot express.
        var rows = await db.Database.SqlQuery<SpeechRow>($"""
            SELECT s.speech_id AS "SpeechId", s.debate_date AS "DebateDate", p.full_name AS "FullName", d.family_key AS "FamilyKey",
                   d.number AS "Number", d.stage AS "Stage", s.speech_type AS "SpeechType", s.amendment_no AS "AmendmentNo", s.words AS "Words",
                   st.label AS "Label", st.target AS "Target", st.agreement_runs AS "AgreementRuns", st.total_runs AS "TotalRuns",
                   st.rationale AS "Rationale", st.run_id AS "RunId",
                   ARRAY(SELECT g.text FROM unnest(s.segment_ids) WITH ORDINALITY u(segment_id, i) JOIN segments g USING (segment_id) ORDER BY u.i)
                       AS "Paragraphs",
                   (SELECT x.source_url FROM utterances u JOIN sittings x USING (sitting_id) WHERE u.utterance_id = s.utterance_ids[1]) AS "SourceUrl"
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN persons p USING (person_id)
            LEFT JOIN (stances st JOIN analysis_runs r USING (run_id))
                   ON st.speech_id = s.speech_id AND r.text_hash = s.text_hash
                  AND st.model = {model} AND st.prompt_hash = {promptHash} AND st.settings_hash = {settingsHash}
            WHERE d.family_key IS NOT NULL AND ({familyFilter}::text[] IS NULL OR d.family_key = ANY({familyFilter}::text[]))
              AND (st.speech_id IS NOT NULL
                   OR EXISTS (SELECT 1 FROM analysis_runs i
                              WHERE i.speech_id = s.speech_id AND i.text_hash = s.text_hash AND i.status = 'invalid'
                                AND i.model = {model} AND i.prompt_hash = {promptHash} AND i.settings_hash = {settingsHash}))
            ORDER BY s.debate_date, s.ord, s.speech_id
            """).ToListAsync(cancellationToken);

        var runIds = rows.Select(r => r.RunId).OfType<long>().Distinct().ToArray();
        var arguments = (await db.Arguments
            .Where(a => runIds.Contains(a.RunId))
            .OrderBy(a => a.RunId).ThenBy(a => a.Ord)
            .Select(a => new { a.RunId, a.Polarity, a.Claim, a.QuoteModel, a.Quote, a.Verification, a.Reason, a.Note })
            .ToListAsync(cancellationToken))
            .ToLookup(a => a.RunId, a => new ReviewArgument(a.Polarity, a.Claim, a.QuoteModel, a.Quote, a.Verification, a.Reason, a.Note));

        return [.. rows.Select(r =>
        {
            var analysed = r.Label is not null;
            return new ReviewSpeech(
                r.SpeechId, r.DebateDate, r.FullName, r.FamilyKey, r.Number, r.Stage, r.SpeechType, r.AmendmentNo, r.Words,
                analysed ? "ok" : "invalid", r.Label, r.Target, r.AgreementRuns ?? 0, r.TotalRuns ?? 0, r.Rationale,
                r.RunId is { } runId ? [.. arguments[runId]] : [], r.Paragraphs, r.SourceUrl);
        })];
    }
}
