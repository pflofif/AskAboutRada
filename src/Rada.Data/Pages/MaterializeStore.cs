using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Rada.Core.Factions;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;
using Rada.Data.Analysis;

namespace Rada.Data.Pages;

/// <summary>A roll-call record with the deputy's faction at the time of the vote.</summary>

/// <summary>How many pages were written, their total size and the largest one.</summary>
public sealed record PageWriteSummary(int Count, long TotalBytes, string LargestKey, int LargestBytes);

public readonly record struct RecordAtVote(int RadaId, int VoteEventId, int Choice, int? FactionCode);

/// <summary>
/// Reads what the pages are built from, a few set-based queries for all families at once, and
/// writes the pages. The faction at the time of a vote always comes from faction_memberships.
/// </summary>
public sealed class MaterializeStore(NpgsqlDataSource dataSource)
{
    // How each faction voted, by membership at the time of the vote; registrations are not votes.
    private const string TalliesSelect = """
        SELECT r.vote_event_id, m.faction_code,
               count(*) FILTER (WHERE r.choice = 1), count(*) FILTER (WHERE r.choice = 2), count(*) FILTER (WHERE r.choice = 3),
               count(*) FILTER (WHERE r.choice = 4), count(*) FILTER (WHERE r.choice = 0)
        FROM vote_records r
        JOIN vote_events v USING (vote_event_id)
        LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
        WHERE v.kind IS DISTINCT FROM 'registration'
        """;

    // Debates of bill families; $1 limits them to some families, NULL means all.
    private const string BillDebates = "d.family_key IS NOT NULL AND ($1::text[] IS NULL OR d.family_key = ANY($1))";

    // Votes taken during a debate: the question's votes on the debate's day.
    private const string DebateVotes = """
        SELECT DISTINCT c.event_date, c.vote_event_id
        FROM chron_events c JOIN vote_events v USING (vote_event_id)
        JOIN debates d ON d.question_id = v.question_id AND d.debate_date = c.event_date
        WHERE c.kind = 'vote' AND
        """ + " " + BillDebates;

    /// <summary>Recomputes <c>vote_faction_tallies</c>. Returns the rows written and the records no membership covers.</summary>
    public async Task<(int Rows, long RecordsWithoutMembership)> RefreshTalliesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.ExecuteAsync(connection, "DELETE FROM vote_faction_tallies", cancellationToken);
        var rows = await Sql.ExecuteAsync(connection, $"""
            INSERT INTO vote_faction_tallies (vote_event_id, faction_code, votes_for, votes_against, abstain, not_voting, absent)
            {TalliesSelect}
            GROUP BY 1, 2
            """, cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT coalesce(sum(votes_for + votes_against + abstain + not_voting + absent), 0)::bigint
            FROM vote_faction_tallies WHERE faction_code IS NULL
            """);
        var uncovered = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        await transaction.CommitAsync(cancellationToken);
        return (rows, uncovered);
    }

    /// <summary>
    /// Rows for the pages of <paramref name="families"/> (all families with debates when <c>null</c>).
    /// With all families, faction tallies come from <c>vote_faction_tallies</c> (refresh it first);
    /// for some, they are computed on the fly.
    /// </summary>
    /// <param name="analysis">The configuration whose analyses of speeches the pages show; none when <c>null</c>.</param>
    public async Task<PageSources> ReadSourcesAsync(
        IReadOnlyList<string>? families, PageProvenance provenance, AnalysisConfiguration? analysis, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        object filter = families is null ? DBNull.Value : families.ToArray();
        var familyOfDebates = $"SELECT d.family_key FROM debates d WHERE {BillDebates}";

        var bills = await ReadAsync(connection, $"""
            SELECT bill_id, number, family_key, role, type, title, registered_at, initiator, rubric, current_phase, current_phase_date, source_url
            FROM bills WHERE family_key IN ({familyOfDebates})
            """, r => new BillRow(r.GetInt32(0), r.GetString(1), r.GetString(2), Text(r, 3), r.GetString(4), r.GetString(5), Date(r, 6),
                Text(r, 7), Text(r, 8), Text(r, 9), Date(r, 10), Text(r, 11)), cancellationToken, filter);

        var passings = await ReadAsync(connection, $"""
            SELECT p.bill_id, p.ord, p.passed_on, p.title
            FROM bill_passings p JOIN bills b USING (bill_id) WHERE b.family_key IN ({familyOfDebates})
            """, r => new PassingRow(r.GetInt32(0), r.GetInt16(1), r.GetFieldValue<DateOnly>(2), r.GetString(3)), cancellationToken, filter);

        var debates = await ReadAsync(connection, $"""
            SELECT d.question_id, d.debate_date, d.family_key, d.number, d.stage, q.title
            FROM debates d JOIN agenda_questions q USING (question_id) WHERE {BillDebates}
            """, r => new DebateRow(r.GetInt64(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), Text(r, 3), r.GetString(4), r.GetString(5)),
            cancellationToken, filter);

        var sittings = await ReadAsync(connection, $"""
            SELECT DISTINCT u.question_id, s.sitting_date, s.sitting_id, s.source_url
            FROM utterances u JOIN sittings s USING (sitting_id)
            JOIN debates d ON d.question_id = u.question_id AND d.debate_date = s.sitting_date
            WHERE {BillDebates}
            """, r => new SittingRow(r.GetInt64(0), r.GetFieldValue<DateOnly>(1), r.GetString(2), Text(r, 3)), cancellationToken, filter);

        var votes = await ReadAsync(connection, $"""
            SELECT v.vote_event_id, v.question_id, dv.event_date, v.at, v.title, v.kind, v.polarity, v.amendment_no, v.target_number,
                   v.votes_for, v.votes_against, v.abstain, v.not_voting, v.absent, v.adopted, v.anchor_segment_id, v.rule_id
            FROM vote_events v JOIN ({DebateVotes}) dv USING (vote_event_id)
            """, r => new VoteRow(r.GetInt32(0), r.GetInt64(1), r.GetFieldValue<DateOnly>(2), r.GetDateTime(3), r.GetString(4), Text(r, 5),
                Int(r, 6), Int(r, 7), Text(r, 8), Int(r, 9), Int(r, 10), Int(r, 11), Int(r, 12), Int(r, 13),
                r.IsDBNull(14) ? null : r.GetBoolean(14), Text(r, 15), Text(r, 16)), cancellationToken, filter);

        var tallies = await ReadAsync(connection, families is null
            ? "SELECT vote_event_id, faction_code, votes_for, votes_against, abstain, not_voting, absent FROM vote_faction_tallies"
            : $"{TalliesSelect} AND r.vote_event_id IN (SELECT vote_event_id FROM ({DebateVotes}) dv) GROUP BY 1, 2",
            r => new TallyRow(r.GetInt32(0), Int(r, 1), new FactionVoteCounts(
                Convert.ToInt32(r.GetValue(2), CultureInfo.InvariantCulture),
                Convert.ToInt32(r.GetValue(3), CultureInfo.InvariantCulture),
                Convert.ToInt32(r.GetValue(4), CultureInfo.InvariantCulture),
                Convert.ToInt32(r.GetValue(5), CultureInfo.InvariantCulture),
                Convert.ToInt32(r.GetValue(6), CultureInfo.InvariantCulture))),
            cancellationToken, families is null ? [] : [filter]);

        var speeches = await ReadAsync(connection, $"""
            SELECT s.speech_id, s.question_id, s.debate_date, s.person_id, p.full_name, s.ord, s.speech_type, s.amendment_no, s.words,
                   s.segment_ids, u.started_at, coalesce(u.all_direct, false), g.text
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN persons p USING (person_id)
            JOIN segments g ON g.segment_id = s.segment_ids[1]
            CROSS JOIN LATERAL (SELECT min(x.started_at) AS started_at, bool_and(x.align_method = 'direct') AS all_direct
                                FROM utterances x WHERE x.utterance_id = ANY(s.utterance_ids)) u
            WHERE {BillDebates}
            """, r => new SpeechRow(r.GetString(0), r.GetInt64(1), r.GetFieldValue<DateOnly>(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
                r.GetString(6), r.GetInt32(7), r.GetInt32(8), r.GetFieldValue<string[]>(9), r.IsDBNull(10) ? null : r.GetDateTime(10),
                r.GetBoolean(11), r.GetString(12)), cancellationToken, filter);

        // The speaker's record in the votes that decide the bill in this debate (polarity + or −),
        // and, for a speech on an amendment, in the vote on that amendment.
        var ownVotes = await ReadAsync(connection, $"""
            SELECT DISTINCT s.speech_id, r.vote_event_id, r.choice
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN person_links l ON l.person_id = s.person_id
            JOIN chron_events c ON c.event_date = s.debate_date AND c.kind = 'vote'
            JOIN vote_events v ON v.vote_event_id = c.vote_event_id AND v.question_id = s.question_id
            JOIN vote_records r ON r.vote_event_id = v.vote_event_id AND r.rada_id = l.rada_id
            WHERE {BillDebates}
              AND (v.polarity <> 0 OR (v.kind = 'amendment' AND s.amendment_no > 0 AND v.amendment_no = s.amendment_no))
            """, r => new OwnVoteRow(r.GetString(0), r.GetInt32(1), r.GetInt16(2)), cancellationToken, filter);

        var links = await ReadAsync(connection, "SELECT person_id, rada_id, method FROM person_links",
            r => new PersonLinkRow(r.GetString(0), r.GetInt32(1), r.GetString(2)), cancellationToken);
        var deputies = await ReadAsync(connection, "SELECT rada_id, full_name, portal_id, date_begin, date_end, profile_url FROM deputies",
            r => new DeputyInfo(r.GetInt32(0), r.GetString(1), Int(r, 2), Date(r, 3), Date(r, 4), Text(r, 5)), cancellationToken);
        var memberships = await ReadAsync(connection, "SELECT rada_id, faction_code, from_at, to_at FROM faction_memberships",
            r => new FactionMembership(r.GetInt32(0), r.GetInt16(1), r.GetDateTime(2), r.IsDBNull(3) ? null : r.GetDateTime(3)), cancellationToken);
        var factions = await ReadAsync(connection, "SELECT code, name, kind FROM rada_factions",
            r => new Faction(r.GetInt16(0), r.GetString(1), Enum.Parse<FactionKind>(r.GetString(2), ignoreCase: true)), cancellationToken);

        var analyses = analysis is null ? [] : await ReadAnalysesAsync(connection, filter, analysis, cancellationToken);

        return new PageSources(bills, passings, debates, sittings, votes, tallies, speeches, ownVotes, links, deputies, memberships, factions, analyses, provenance);
    }

    /// <summary>
    /// The stance of each speech under the configuration, with the arguments of its representative run, and the speeches
    /// whose every run was invalid. A stance counts only while the speech text is the one the run read.
    /// </summary>
    private static async Task<List<SpeechAnalysisRow>> ReadAnalysesAsync(
        NpgsqlConnection connection, object? filter, AnalysisConfiguration analysis, CancellationToken cancellationToken)
    {
        object?[] parameters = [filter, analysis.Model, analysis.PromptHash, analysis.SettingsHash];
        const string Stances = $"""
            FROM stances st
            JOIN analysis_runs r USING (run_id)
            JOIN speeches s ON s.speech_id = st.speech_id AND s.text_hash = r.text_hash
            JOIN debates d USING (question_id, debate_date)
            WHERE {BillDebates} AND st.model = $2 AND st.prompt_hash = $3 AND st.settings_hash = $4
            """;

        var arguments = (await ReadAsync(connection, $"""
            SELECT st.speech_id, a.claim, a.polarity, a.segment_id, a.quote, a.char_start, a.char_end, a.verification
            {Stances.Replace("FROM stances st", "FROM stances st JOIN arguments a USING (run_id)", StringComparison.Ordinal)}
            ORDER BY st.speech_id, a.ord
            """, r => (SpeechId: r.GetString(0), Row: new AnalysisArgumentRow(r.GetString(1), r.GetString(2), Text(r, 3), Text(r, 4), Int(r, 5), Int(r, 6), r.GetString(7))),
            cancellationToken, parameters)).ToLookup(a => a.SpeechId, a => a.Row, StringComparer.Ordinal);

        var rows = await ReadAsync(connection, $"""
            SELECT st.speech_id, st.label, st.target, st.rationale, st.agreement_runs, st.total_runs,
                   ARRAY(SELECT jsonb_array_elements_text(r.output->'stance'->'evidence')), r.model, r.prompt_version, r.created_at
            {Stances}
            """, r => new SpeechAnalysisRow(r.GetString(0), "ok", r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt16(4), r.GetInt16(5),
                r.GetFieldValue<string[]>(6), r.GetString(7), r.GetString(8), r.GetFieldValue<DateTimeOffset>(9), [.. arguments[r.GetString(0)]]),
            cancellationToken, parameters);

        rows.AddRange(await ReadAsync(connection, $"""
            SELECT DISTINCT ON (s.speech_id) s.speech_id, r.model, r.prompt_version, r.created_at
            FROM analysis_runs r
            JOIN speeches s ON s.speech_id = r.speech_id AND s.text_hash = r.text_hash
            JOIN debates d USING (question_id, debate_date)
            WHERE {BillDebates} AND r.model = $2 AND r.prompt_hash = $3 AND r.settings_hash = $4 AND r.status = 'invalid'
              AND NOT EXISTS (SELECT 1 FROM stances st
                              WHERE st.speech_id = s.speech_id AND st.model = $2 AND st.prompt_hash = $3 AND st.settings_hash = $4)
            ORDER BY s.speech_id, r.created_at DESC
            """, r => new SpeechAnalysisRow(r.GetString(0), "invalid", null, null, null, 0, 0, [], r.GetString(1), r.GetString(2),
                r.GetFieldValue<DateTimeOffset>(3), []), cancellationToken, parameters));
        return rows;
    }

    /// <summary>The latest snapshot version of each source.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ReadSnapshotsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await ReadAsync(connection, "SELECT DISTINCT ON (source) source, version FROM source_snapshots ORDER BY source, snapshot_id DESC",
            r => (Source: r.GetString(0), Version: r.GetString(1)), cancellationToken);
        return rows.ToDictionary(r => r.Source, r => r.Version, StringComparer.Ordinal);
    }

    /// <summary>Every vote with the bill family of its question, for the deputy pages.</summary>
    public async Task<IReadOnlyList<VoteInfo>> ReadVotesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await ReadAsync(connection, """
            SELECT v.vote_event_id, v.at, v.title, v.kind, v.polarity, q.family_key, q.number
            FROM vote_events v LEFT JOIN agenda_questions q USING (question_id)
            """, r => new VoteInfo(r.GetInt32(0), r.GetDateTime(1), r.GetString(2), Text(r, 3), Int(r, 4), Text(r, 5), Text(r, 6)), cancellationToken);
    }

    /// <summary>Every roll-call record of a vote (not a registration) with the deputy's faction at the time, streamed.</summary>
    public async IAsyncEnumerable<RecordAtVote> ReadRecordsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT r.rada_id, r.vote_event_id, r.choice, m.faction_code
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            WHERE v.kind IS DISTINCT FROM 'registration'
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return new RecordAtVote(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt16(2), reader.IsDBNull(3) ? null : reader.GetInt16(3));
        }
    }

    /// <summary>Replaces every bill page in one transaction: readers see the old pages until it commits.</summary>
    public async Task<PageWriteSummary> WriteBillPagesAsync(IEnumerable<BillPageRecord> pages, PageProvenance provenance, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.ExecuteAsync(connection, "DELETE FROM bill_pages", cancellationToken);
        var sizes = new Sizes();
        await using (var importer = await connection.BeginBinaryImportAsync("""
            COPY bill_pages (family_key, title, numbers, last_date, debates, speeches, pipeline_version, built_at, payload) FROM STDIN (FORMAT BINARY)
            """, cancellationToken))
        {
            foreach (var page in pages)
            {
                await importer.StartRowAsync(cancellationToken);
                await importer.WriteAsync(page.FamilyKey, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(page.Title, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(page.Numbers.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(page.LastDate, NpgsqlDbType.Date, cancellationToken);
                await importer.WriteAsync(page.Debates, NpgsqlDbType.Integer, cancellationToken);
                await importer.WriteAsync(page.Speeches, NpgsqlDbType.Integer, cancellationToken);
                await importer.WriteAsync(provenance.PipelineVersion, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(provenance.BuiltAt, NpgsqlDbType.TimestampTz, cancellationToken);
                await importer.WriteAsync(sizes.Add(page.FamilyKey, JsonSerializer.Serialize(page.Page, PagesJson.Compact.BillPage)), NpgsqlDbType.Json, cancellationToken);
            }

            await importer.CompleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return sizes.Summary();
    }

    /// <summary>Replaces the analysis of every speech the API serves, in one transaction.</summary>
    public async Task<int> WriteSpeechAnalysesAsync(IEnumerable<(string SpeechId, SpeechAnalysisPage Page)> analyses, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.ExecuteAsync(connection, "DELETE FROM speech_analysis_pages", cancellationToken);
        var count = 0;
        await using (var importer = await connection.BeginBinaryImportAsync("COPY speech_analysis_pages (speech_id, payload) FROM STDIN (FORMAT BINARY)", cancellationToken))
        {
            foreach (var (speechId, page) in analyses)
            {
                await importer.StartRowAsync(cancellationToken);
                await importer.WriteAsync(speechId, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(JsonSerializer.Serialize(page, PagesJson.Compact.SpeechAnalysisPage), NpgsqlDbType.Json, cancellationToken);
                count++;
            }

            await importer.CompleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return count;
    }

    /// <summary>Replaces every deputy page in one transaction.</summary>
    public async Task<PageWriteSummary> WriteDeputyPagesAsync(IEnumerable<DeputyPageRecord> pages, PageProvenance provenance, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.ExecuteAsync(connection, "DELETE FROM deputy_pages", cancellationToken);
        var sizes = new Sizes();
        await using (var importer = await connection.BeginBinaryImportAsync("""
            COPY deputy_pages (rada_id, rada_ids, person_id, full_name, names, speeches, pipeline_version, built_at, payload) FROM STDIN (FORMAT BINARY)
            """, cancellationToken))
        {
            foreach (var page in pages)
            {
                await importer.StartRowAsync(cancellationToken);
                await importer.WriteAsync(page.RadaId, NpgsqlDbType.Integer, cancellationToken);
                await importer.WriteAsync(page.RadaIds.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Integer, cancellationToken);
                if (page.PersonId is null)
                {
                    await importer.WriteNullAsync(cancellationToken);
                }
                else
                {
                    await importer.WriteAsync(page.PersonId, NpgsqlDbType.Text, cancellationToken);
                }

                await importer.WriteAsync(page.FullName, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(page.Names, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(page.Speeches, NpgsqlDbType.Integer, cancellationToken);
                await importer.WriteAsync(provenance.PipelineVersion, NpgsqlDbType.Text, cancellationToken);
                await importer.WriteAsync(provenance.BuiltAt, NpgsqlDbType.TimestampTz, cancellationToken);
                await importer.WriteAsync(sizes.Add(page.RadaId.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(page.Page, PagesJson.Compact.DeputyPage)),
                    NpgsqlDbType.Json, cancellationToken);
            }

            await importer.CompleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return sizes.Summary();
    }

    private sealed class Sizes
    {
        private int _count;
        private long _total;
        private string _largestKey = "";
        private int _largest;

        public string Add(string key, string json)
        {
            var bytes = Encoding.UTF8.GetByteCount(json);
            (_count, _total) = (_count + 1, _total + bytes);
            if (bytes > _largest)
            {
                (_largestKey, _largest) = (key, bytes);
            }

            return json;
        }

        public PageWriteSummary Summary() => new(_count, _total, _largestKey, _largest);
    }

    private static async Task<List<T>> ReadAsync<T>(
        NpgsqlConnection connection, string sql, Func<NpgsqlDataReader, T> map, CancellationToken cancellationToken, params object?[] parameters)
    {
        await using var command = Sql.Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static int? Int(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : Convert.ToInt32(reader.GetValue(ordinal), CultureInfo.InvariantCulture);

    private static DateOnly? Date(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateOnly>(ordinal);
}
