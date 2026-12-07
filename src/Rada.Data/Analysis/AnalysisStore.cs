using Microsoft.EntityFrameworkCore;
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
public sealed class AnalysisStore(IDbContextFactory<RadaDbContext> contexts)
{
    private sealed record ItemRow(
        string SpeechId, string TextHash, int Words, string? Number, string FamilyKey, string Title, string Stage, string SpeechType,
        int AmendmentNo, string PersonId, string[] SegmentIds, string[] Texts);

    /// <summary>Speeches of bill families in the order they were made.</summary>
    /// <param name="families">Family keys; null for every family.</param>
    public async Task<IReadOnlyList<AnalysisItem>> ReadItemsAsync(
        IReadOnlyCollection<string>? families, IReadOnlyCollection<string> speechTypes, int minWords, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var familyFilter = families?.ToArray();
        var types = speechTypes.ToArray();

        // The paragraphs in the order of the speech: unnest ... WITH ORDINALITY, which LINQ cannot express.
        var rows = await db.Database.SqlQuery<ItemRow>($"""
            SELECT s.speech_id AS "SpeechId", s.text_hash AS "TextHash", s.words AS "Words", d.number AS "Number", d.family_key AS "FamilyKey",
                   q.title AS "Title", d.stage AS "Stage", s.speech_type AS "SpeechType", s.amendment_no AS "AmendmentNo", s.person_id AS "PersonId",
                   s.segment_ids AS "SegmentIds",
                   ARRAY(SELECT g.text FROM unnest(s.segment_ids) WITH ORDINALITY u(segment_id, i) JOIN segments g USING (segment_id) ORDER BY u.i) AS "Texts"
            FROM speeches s JOIN debates d USING (question_id, debate_date) JOIN agenda_questions q USING (question_id)
            WHERE d.family_key IS NOT NULL AND ({familyFilter}::text[] IS NULL OR d.family_key = ANY({familyFilter}::text[]))
              AND s.speech_type = ANY({types}) AND s.words >= {minWords}
            ORDER BY s.debate_date, s.ord, s.speech_id
            """).ToListAsync(cancellationToken);

        var speeches = new List<(string SpeechId, string TextHash, int Words, AnalysisSubject Subject, string PersonId, IReadOnlyList<SegmentText> Paragraphs)>();
        foreach (var row in rows)
        {
            if (row.Texts.Length != row.SegmentIds.Length)
            {
                throw new InvalidOperationException($"Speech {row.SpeechId} refers to {row.SegmentIds.Length - row.Texts.Length} missing segments.");
            }

            var subject = new AnalysisSubject(row.Number, row.FamilyKey, row.Title, row.Stage, row.SpeechType, row.AmendmentNo);
            speeches.Add((row.SpeechId, row.TextHash, row.Words, subject, row.PersonId,
                [.. row.SegmentIds.Zip(row.Texts, (id, text) => new SegmentText(id, text))]));
        }

        var personIds = speeches.Select(s => s.PersonId).Distinct().ToArray();
        var names = (await db.PersonNames
            .Where(n => personIds.Contains(n.PersonId))
            .OrderBy(n => n.PersonId).ThenBy(n => n.Ord)
            .Select(n => new { n.PersonId, n.Surname, n.Forename, n.Patronymic })
            .ToListAsync(cancellationToken))
            .ToLookup(n => n.PersonId, n => new PersonNameForm(n.Surname, n.Forename, n.Patronymic), StringComparer.Ordinal);

        return [.. speeches.Select(s => new AnalysisItem(s.SpeechId, s.TextHash, s.Words, s.Subject, s.Paragraphs, [.. names[s.PersonId]]))];
    }

    /// <summary>Short names of the factions and groups of the convocation, for masking.</summary>
    public async Task<IReadOnlyList<string>> ReadFactionNamesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var names = await db.RadaFactions.Where(f => f.Kind != "none").OrderBy(f => f.Code).Select(f => f.Name).ToListAsync(cancellationToken);
        return [.. names.Select(FactionNames.ShortName)];
    }

    /// <summary>
    /// Inputs the configuration has already analysed: ok, or invalid after the repair attempt (a new call would
    /// cost as much and is not owed one). Errors are not finished: a rerun retries them.
    /// </summary>
    public async Task<HashSet<(string InputHash, int RunNo)>> ReadFinishedAsync(AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var finished = await db.AnalysisRuns
            .Where(r => r.Model == configuration.Model && r.PromptHash == configuration.PromptHash && r.SettingsHash == configuration.SettingsHash
                && (r.Status == "ok" || r.Status == "invalid"))
            .Select(r => new { r.InputHash, r.RunNo })
            .ToListAsync(cancellationToken);
        return [.. finished.Select(r => (r.InputHash, (int)r.RunNo))];
    }

    /// <summary>Records a call as soon as it is made, so an interrupted run goes on from there; a retried call replaces its row.</summary>
    /// <returns>The run's id.</returns>
    public async Task<long> WriteRunAsync(AnalysisConfiguration configuration, AnalysisRun run, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // An upsert, which EF Core does not have; ToListAsync runs the statement as it is, without composing over it.
        var ids = await db.Database.SqlQuery<long>($"""
            INSERT INTO analysis_runs (speech_id, input_hash, text_hash, model, settings, settings_hash, prompt_version, prompt_hash,
                                       run_no, status, attempts, output, raw_output, error, tokens_in, tokens_out, latency_ms)
            VALUES ({run.SpeechId}, {run.InputHash}, {run.TextHash}, {configuration.Model}, {configuration.Settings}::jsonb, {configuration.SettingsHash},
                    {configuration.PromptVersion}, {configuration.PromptHash}, {(short)run.RunNo}, {DbCodes.Of(run.Status)}, {(short)run.Attempts},
                    {run.Output}::jsonb, {run.RawOutput}, {run.Error}, {run.TokensIn}, {run.TokensOut}, {run.LatencyMs})
            ON CONFLICT (input_hash, model, settings_hash, run_no) DO UPDATE SET
                text_hash = EXCLUDED.text_hash, status = EXCLUDED.status, attempts = EXCLUDED.attempts, output = EXCLUDED.output,
                raw_output = EXCLUDED.raw_output, error = EXCLUDED.error, tokens_in = EXCLUDED.tokens_in,
                tokens_out = EXCLUDED.tokens_out, latency_ms = EXCLUDED.latency_ms, created_at = now()
            RETURNING run_id AS "Value"
            """).ToListAsync(cancellationToken);
        return ids[0];
    }

    /// <summary>Every configuration that has runs; <see cref="AnalysisConfiguration.Settings"/> as jsonb gives it back.</summary>
    public async Task<IReadOnlyList<AnalysisConfiguration>> ReadConfigurationsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Database.SqlQuery<AnalysisConfiguration>($"""
            SELECT DISTINCT ON (model, prompt_hash, settings_hash)
                   model AS "Model", prompt_version AS "PromptVersion", prompt_hash AS "PromptHash", settings::text AS "Settings",
                   settings_hash AS "SettingsHash"
            FROM analysis_runs ORDER BY model, prompt_hash, settings_hash
            """).ToListAsync(cancellationToken);
    }

    /// <summary>Bill families of the speeches the configuration's runs were made for, as the debates are now.</summary>
    public async Task<IReadOnlyList<string>> ReadRunFamiliesAsync(AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (
            from r in db.AnalysisRuns
            join s in db.Speeches on r.SpeechId equals s.SpeechId
            join d in db.Debates on new { s.QuestionId, s.DebateDate } equals new { d.QuestionId, d.DebateDate }
            where r.Model == configuration.Model && r.PromptHash == configuration.PromptHash && r.SettingsHash == configuration.SettingsHash
                && d.FamilyKey != null
            select d.FamilyKey!)
            .Distinct()
            .OrderBy(f => f)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Successful runs of the configuration.</summary>
    public async Task<IReadOnlyList<StoredRun>> ReadRunsAsync(AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.AnalysisRuns
            .Where(r => r.Model == configuration.Model && r.PromptHash == configuration.PromptHash && r.SettingsHash == configuration.SettingsHash
                && r.Status == "ok")
            .OrderBy(r => r.InputHash).ThenBy(r => r.RunNo)
            .Select(r => new StoredRun(r.RunId, r.SpeechId, r.InputHash, r.RunNo, r.Output!))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Replaces every stance and argument of the configuration: verifying quotes again costs no calls.</summary>
    public async Task ReplaceVerdictsAsync(
        AnalysisConfiguration configuration, IReadOnlyList<StanceRow> stances, IReadOnlyList<ArgumentRow> arguments, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = db.Connection();

        await db.Arguments
            .Where(a => db.AnalysisRuns.Any(r => r.RunId == a.RunId
                && r.Model == configuration.Model && r.PromptHash == configuration.PromptHash && r.SettingsHash == configuration.SettingsHash))
            .ExecuteDeleteAsync(cancellationToken);
        await db.Stances
            .Where(s => s.Model == configuration.Model && s.PromptHash == configuration.PromptHash && s.SettingsHash == configuration.SettingsHash)
            .ExecuteDeleteAsync(cancellationToken);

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
