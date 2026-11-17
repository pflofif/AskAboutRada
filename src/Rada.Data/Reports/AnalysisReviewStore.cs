using Npgsql;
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
public sealed class AnalysisReviewStore(NpgsqlDataSource dataSource)
{
    /// <summary>Speeches of the families with a stance or only invalid runs under the configuration, in the order they were made.</summary>
    /// <param name="families">Family keys; null for every family the configuration has runs in.</param>
    public async Task<IReadOnlyList<ReviewSpeech>> ReadAsync(
        AnalysisConfiguration configuration, IReadOnlyCollection<string>? families, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var speeches = new List<(ReviewSpeech Speech, long? RunId)>();
        await using (var command = Sql.Command(connection, """
            SELECT s.speech_id, s.debate_date, p.full_name, d.family_key, d.number, d.stage, s.speech_type, s.amendment_no, s.words,
                   st.label, st.target, st.agreement_runs, st.total_runs, st.rationale, st.run_id,
                   ARRAY(SELECT g.text FROM unnest(s.segment_ids) WITH ORDINALITY u(segment_id, i) JOIN segments g USING (segment_id) ORDER BY u.i),
                   (SELECT x.source_url FROM utterances u JOIN sittings x USING (sitting_id) WHERE u.utterance_id = s.utterance_ids[1])
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN persons p USING (person_id)
            LEFT JOIN (stances st JOIN analysis_runs r USING (run_id))
                   ON st.speech_id = s.speech_id AND r.text_hash = s.text_hash
                  AND st.model = $2 AND st.prompt_hash = $3 AND st.settings_hash = $4
            WHERE d.family_key IS NOT NULL AND ($1::text[] IS NULL OR d.family_key = ANY($1))
              AND (st.speech_id IS NOT NULL
                   OR EXISTS (SELECT 1 FROM analysis_runs i
                              WHERE i.speech_id = s.speech_id AND i.text_hash = s.text_hash AND i.status = 'invalid'
                                AND i.model = $2 AND i.prompt_hash = $3 AND i.settings_hash = $4))
            ORDER BY s.debate_date, s.ord, s.speech_id
            """, families?.ToArray(), configuration.Model, configuration.PromptHash, configuration.SettingsHash))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var analysed = !reader.IsDBNull(9);
                speeches.Add((new ReviewSpeech(
                    reader.GetString(0), reader.GetFieldValue<DateOnly>(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetInt32(7), reader.GetInt32(8),
                    analysed ? "ok" : "invalid", analysed ? reader.GetString(9) : null, analysed ? reader.GetString(10) : null,
                    analysed ? reader.GetInt16(11) : 0, analysed ? reader.GetInt16(12) : 0, analysed ? reader.GetString(13) : null,
                    [], reader.GetFieldValue<string[]>(15), reader.IsDBNull(16) ? null : reader.GetString(16)),
                    analysed ? reader.GetInt64(14) : null));
            }
        }

        var runIds = speeches.Where(s => s.RunId is not null).Select(s => s.RunId!.Value).Distinct().ToArray();
        var arguments = new List<(long RunId, ReviewArgument Argument)>();
        await using (var command = Sql.Command(connection, """
            SELECT run_id, polarity, claim, quote_model, quote, verification, reason, note
            FROM arguments WHERE run_id = ANY($1) ORDER BY run_id, ord
            """, (object)runIds))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                arguments.Add((reader.GetInt64(0), new ReviewArgument(reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7))));
            }
        }

        var byRun = arguments.ToLookup(a => a.RunId, a => a.Argument);
        return [.. speeches.Select(s => s.RunId is { } runId ? s.Speech with { Arguments = [.. byRun[runId]] } : s.Speech)];
    }
}
