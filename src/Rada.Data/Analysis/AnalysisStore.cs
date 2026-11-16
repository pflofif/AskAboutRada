using Npgsql;
using Rada.Core.Analysis;
using Rada.Core.Debates;
using Rada.Core.Factions;

namespace Rada.Data.Analysis;

/// <summary>A speech to analyse with everything its input is rendered from (design M3 §4).</summary>
/// <param name="Paragraphs"><c>segments.text</c> in the order of the speech.</param>
/// <param name="SpeakerNames">Every name the speaker carried, for masking.</param>
public sealed record AnalysisItem(
    string SpeechId, string TextHash, int Words, AnalysisSubject Subject,
    IReadOnlyList<SegmentText> Paragraphs, IReadOnlyList<PersonNameForm> SpeakerNames);

/// <summary>One way of analysing; the results of each are kept apart, so models and prompts can be compared.</summary>
/// <param name="Model">provider:model, e.g. ollama:qwen3:8b.</param>
/// <param name="Settings">JSON: temperature, thinking, context size.</param>
public sealed record AnalysisConfiguration(string Model, string PromptVersion, string PromptHash, string Settings, string SettingsHash);

/// <summary>One call of the model for one input; failed calls are kept too.</summary>
/// <param name="Output">The parsed output as JSON; null unless ok.</param>
/// <param name="RawOutput">The answer as returned, kept when it is invalid.</param>
public sealed record AnalysisRun(
    string SpeechId, string InputHash, string TextHash, int RunNo, AnalysisRunStatus Status, int Attempts,
    string? Output, string? RawOutput, string? Error, int? TokensIn, int? TokensOut, int? LatencyMs);

/// <summary>A successful run as stored, for checking its quotes again.</summary>
public sealed record StoredRun(long RunId, string SpeechId, string InputHash, int RunNo, string Output);

/// <summary>The stance of a speech under one configuration; the rationale comes from the representative run.</summary>
public sealed record StanceRow(string SpeechId, string InputHash, StanceResult Result, string Rationale, long RunId);

/// <summary>An argument of a run with its quote checked. One row per run, under the speech the run was made for.</summary>
/// <param name="SegmentId">The paragraph the quote was found in; null when rejected.</param>
public sealed record ArgumentRow(long RunId, int Ord, string SpeechId, ArgumentOutput Argument, QuoteCheck Check, string? SegmentId);

/// <summary>
/// The analysis tables (migration 0009): the queue of speeches, every call of the model, the stances and arguments.
/// Runs are keyed by their input, not by a speech, so rebuilding speeches loses nothing.
/// </summary>
public sealed class AnalysisStore(NpgsqlDataSource dataSource)
{
    /// <summary>Speeches of bill families in the order they were made.</summary>
    /// <param name="families">Family keys; null for every family.</param>
    public async Task<IReadOnlyList<AnalysisItem>> ReadItemsAsync(
        IReadOnlyCollection<string>? families, IReadOnlyCollection<string> speechTypes, int minWords, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var speeches = new List<(string SpeechId, string TextHash, int Words, AnalysisSubject Subject, string PersonId, IReadOnlyList<SegmentText> Paragraphs)>();
        await using (var command = Sql.Command(connection, """
            SELECT s.speech_id, s.text_hash, s.words, d.number, d.family_key, q.title, d.stage, s.speech_type, s.amendment_no, s.person_id,
                   s.segment_ids,
                   ARRAY(SELECT g.text FROM unnest(s.segment_ids) WITH ORDINALITY u(segment_id, i) JOIN segments g USING (segment_id) ORDER BY u.i)
            FROM speeches s JOIN debates d USING (question_id, debate_date) JOIN agenda_questions q USING (question_id)
            WHERE d.family_key IS NOT NULL AND ($1::text[] IS NULL OR d.family_key = ANY($1))
              AND s.speech_type = ANY($2) AND s.words >= $3
            ORDER BY s.debate_date, s.ord, s.speech_id
            """, families?.ToArray(), speechTypes.ToArray(), minWords))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var speechId = reader.GetString(0);
                var segmentIds = reader.GetFieldValue<string[]>(10);
                var texts = reader.GetFieldValue<string[]>(11);
                if (texts.Length != segmentIds.Length)
                {
                    throw new InvalidOperationException($"Speech {speechId} refers to {segmentIds.Length - texts.Length} missing segments.");
                }

                var subject = new AnalysisSubject(
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4), reader.GetString(5),
                    reader.GetString(6), reader.GetString(7), reader.GetInt32(8));
                speeches.Add((speechId, reader.GetString(1), reader.GetInt32(2), subject, reader.GetString(9),
                    [.. segmentIds.Zip(texts, (id, text) => new SegmentText(id, text))]));
            }
        }

        var names = new Dictionary<string, List<PersonNameForm>>(StringComparer.Ordinal);
        await using (var command = Sql.Command(connection, """
            SELECT person_id, surname, forename, patronymic FROM person_names WHERE person_id = ANY($1) ORDER BY person_id, ord
            """, (object)speeches.Select(s => s.PersonId).Distinct().ToArray()))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var personId = reader.GetString(0);
                if (!names.TryGetValue(personId, out var forms))
                {
                    names[personId] = forms = [];
                }

                forms.Add(new PersonNameForm(reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
            }
        }

        return [.. speeches.Select(s => new AnalysisItem(s.SpeechId, s.TextHash, s.Words, s.Subject, s.Paragraphs,
            names.TryGetValue(s.PersonId, out var forms) ? forms : []))];
    }

    /// <summary>Short names of the factions and groups of the convocation, for masking.</summary>
    public async Task<IReadOnlyList<string>> ReadFactionNamesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var names = new List<string>();
        await using var command = Sql.Command(connection, "SELECT name FROM rada_factions WHERE kind <> 'none' ORDER BY code");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(FactionNames.ShortName(reader.GetString(0)));
        }

        return names;
    }

    /// <summary>
    /// Inputs the configuration has already analysed: ok, or invalid after the repair attempt (a new call would
    /// cost as much and is not owed one). Errors are not finished: a rerun retries them.
    /// </summary>
    public async Task<HashSet<(string InputHash, int RunNo)>> ReadFinishedAsync(AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var finished = new HashSet<(string, int)>();
        await using var command = Sql.Command(connection, """
            SELECT input_hash, run_no FROM analysis_runs
            WHERE model = $1 AND prompt_hash = $2 AND settings_hash = $3 AND status IN ('ok', 'invalid')
            """, configuration.Model, configuration.PromptHash, configuration.SettingsHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            finished.Add((reader.GetString(0), reader.GetInt16(1)));
        }

        return finished;
    }

    /// <summary>Records a call as soon as it is made, so an interrupted run goes on from there; a retried call replaces its row.</summary>
    /// <returns>The run's id.</returns>
    public async Task<long> WriteRunAsync(AnalysisConfiguration configuration, AnalysisRun run, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            INSERT INTO analysis_runs (speech_id, input_hash, text_hash, model, settings, settings_hash, prompt_version, prompt_hash,
                                       run_no, status, attempts, output, raw_output, error, tokens_in, tokens_out, latency_ms)
            VALUES ($1, $2, $3, $4, $5::jsonb, $6, $7, $8, $9, $10, $11, $12::jsonb, $13, $14, $15, $16, $17)
            ON CONFLICT (input_hash, model, settings_hash, run_no) DO UPDATE SET
                text_hash = EXCLUDED.text_hash, status = EXCLUDED.status, attempts = EXCLUDED.attempts, output = EXCLUDED.output,
                raw_output = EXCLUDED.raw_output, error = EXCLUDED.error, tokens_in = EXCLUDED.tokens_in,
                tokens_out = EXCLUDED.tokens_out, latency_ms = EXCLUDED.latency_ms, created_at = now()
            RETURNING run_id
            """,
            run.SpeechId, run.InputHash, run.TextHash, configuration.Model, configuration.Settings, configuration.SettingsHash,
            configuration.PromptVersion, configuration.PromptHash, (short)run.RunNo, DbCodes.Of(run.Status), (short)run.Attempts,
            run.Output, run.RawOutput, run.Error, run.TokensIn, run.TokensOut, run.LatencyMs);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Every configuration that has runs; <see cref="AnalysisConfiguration.Settings"/> as jsonb gives it back.</summary>
    public async Task<IReadOnlyList<AnalysisConfiguration>> ReadConfigurationsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var configurations = new List<AnalysisConfiguration>();
        await using var command = Sql.Command(connection, """
            SELECT DISTINCT ON (model, prompt_hash, settings_hash) model, prompt_version, prompt_hash, settings::text, settings_hash
            FROM analysis_runs ORDER BY model, prompt_hash, settings_hash
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            configurations.Add(new AnalysisConfiguration(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }

        return configurations;
    }

    /// <summary>Bill families of the speeches the configuration's runs were made for, as the debates are now.</summary>
    public async Task<IReadOnlyList<string>> ReadRunFamiliesAsync(AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var families = new List<string>();
        await using var command = Sql.Command(connection, """
            SELECT DISTINCT d.family_key
            FROM analysis_runs r JOIN speeches s USING (speech_id) JOIN debates d USING (question_id, debate_date)
            WHERE r.model = $1 AND r.prompt_hash = $2 AND r.settings_hash = $3 AND d.family_key IS NOT NULL
            ORDER BY 1
            """, configuration.Model, configuration.PromptHash, configuration.SettingsHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            families.Add(reader.GetString(0));
        }

        return families;
    }

    /// <summary>Successful runs of the configuration.</summary>
    public async Task<IReadOnlyList<StoredRun>> ReadRunsAsync(AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var runs = new List<StoredRun>();
        await using var command = Sql.Command(connection, """
            SELECT run_id, speech_id, input_hash, run_no, output::text FROM analysis_runs
            WHERE model = $1 AND prompt_hash = $2 AND settings_hash = $3 AND status = 'ok'
            ORDER BY input_hash, run_no
            """, configuration.Model, configuration.PromptHash, configuration.SettingsHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            runs.Add(new StoredRun(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt16(3), reader.GetString(4)));
        }

        return runs;
    }

    /// <summary>Replaces every stance and argument of the configuration: verifying quotes again costs no calls.</summary>
    public async Task ReplaceVerdictsAsync(
        AnalysisConfiguration configuration, IReadOnlyList<StanceRow> stances, IReadOnlyList<ArgumentRow> arguments, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.ExecuteAsync(connection, """
            DELETE FROM arguments a USING analysis_runs r
            WHERE a.run_id = r.run_id AND r.model = $1 AND r.prompt_hash = $2 AND r.settings_hash = $3
            """, cancellationToken, configuration.Model, configuration.PromptHash, configuration.SettingsHash);
        await Sql.ExecuteAsync(connection, "DELETE FROM stances WHERE model = $1 AND prompt_hash = $2 AND settings_hash = $3",
            cancellationToken, configuration.Model, configuration.PromptHash, configuration.SettingsHash);

        await Sql.CopyAsync(connection, "stances",
            ["speech_id", "model", "prompt_hash", "settings_hash", "input_hash", "label", "target", "agreement_runs", "total_runs", "rationale", "run_id"],
            stances,
            s => [s.SpeechId, configuration.Model, configuration.PromptHash, configuration.SettingsHash, s.InputHash,
                  DbCodes.Of(s.Result.Label), DbCodes.Of(s.Result.Target), (short)s.Result.AgreementRuns, (short)s.Result.TotalRuns, s.Rationale, s.RunId],
            cancellationToken);
        await Sql.CopyAsync(connection, "arguments",
            ["run_id", "ord", "speech_id", "claim", "polarity", "paragraph", "quote_model", "segment_id", "quote", "char_start", "char_end",
             "verification", "reason", "note", "similarity"],
            arguments,
            a =>
            {
                // A kept quote fills the span columns, a rejection only the reason; the rest stay null.
                var kept = a.Check as KeptQuote;
                return [a.RunId, (short)a.Ord, a.SpeechId, a.Argument.Claim, DbCodes.Of(a.Argument.Polarity), a.Argument.Quote.Paragraph, a.Argument.Quote.Text,
                        a.SegmentId, kept?.Quote, kept?.CharStart, kept?.CharEnd, DbCodes.Of(a.Check.Verification), (a.Check as RejectedQuote)?.Reason,
                        (a.Check as ExactQuote)?.Note, (float?)kept?.Similarity];
            },
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
