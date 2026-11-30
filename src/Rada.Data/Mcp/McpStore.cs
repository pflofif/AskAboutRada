using System.Globalization;
using System.Text;
using Npgsql;
using Rada.Core.Bills;
using Rada.Core.Factions;
using Rada.Core.Mcp;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Data.Mcp;

/// <summary>A stored bill page found by any number of its family, before its payload is read.</summary>
public sealed record BillPageKey(string FamilyKey, DateTimeOffset BuiltAt);

/// <summary>
/// The reads of the MCP server that the site's <see cref="PagesStore"/> does not have (docs/en/plans/mcp.md §4): the roll
/// call of one vote, a deputy's votes on one bill, the paragraphs of speeches, a registered bill without a page, and
/// what the data covers. Read-only. A faction at a moment comes from faction_memberships, never from the portal's
/// code in vote_records.
/// </summary>
public sealed class McpStore(NpgsqlDataSource dataSource)
{
    /// <summary>The page of the family a number belongs to (any member's number, however typed), without its payload.</summary>
    public async Task<BillPageKey?> FindBillPageAsync(string number, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, "SELECT family_key, built_at FROM bill_pages WHERE numbers @> ARRAY[$1] LIMIT 1", Normalize(number));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new BillPageKey(reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1)) : null;
    }

    /// <summary>The stored JSON of a family's page.</summary>
    public async Task<string?> GetBillPayloadAsync(string familyKey, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, "SELECT payload::text FROM bill_pages WHERE family_key = $1", familyKey);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    /// <summary>The family whose page holds a debate of this agenda question.</summary>
    public async Task<string?> FamilyOfQuestionAsync(long questionId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT d.family_key FROM debates d JOIN bill_pages b USING (family_key) WHERE d.question_id = $1 ORDER BY d.debate_date LIMIT 1
            """, questionId);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    /// <summary>A bill as the register has it, for a "not found" that says what is known.</summary>
    public async Task<RegisteredBill?> GetRegisteredBillAsync(string number, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT number, registered_at, initiator, title, source_url FROM bills WHERE number = $1 ORDER BY bill_id LIMIT 1
            """, Normalize(number));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new RegisteredBill(reader.GetString(0), Date(reader, 1), Text(reader, 2), reader.GetString(3), Text(reader, 4))
            : null;
    }

    /// <summary>
    /// One vote with its result by faction and its roll call, each deputy with the faction of their official
    /// membership at the moment of the vote.
    /// </summary>
    public async Task<VoteFacts?> GetVoteAsync(int voteEventId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        VoteFacts? vote;
        await using (var command = Sql.Command(connection, """
            SELECT v.vote_event_id, v.at, v.title, v.kind, v.polarity, v.amendment_no, v.votes_for, v.votes_against, v.abstain, v.not_voting, v.absent,
                   v.adopted, v.anchor_segment_id, q.number, q.family_key,
                   (SELECT d.stage FROM debates d WHERE d.question_id = v.question_id AND d.debate_date = v.at::date),
                   (SELECT s.source_url FROM segments g JOIN utterances u USING (utterance_id) JOIN sittings s USING (sitting_id) WHERE g.segment_id = v.anchor_segment_id)
            FROM vote_events v LEFT JOIN agenda_questions q USING (question_id)
            WHERE v.vote_event_id = $1
            """, voteEventId))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            vote = new VoteFacts(reader.GetInt32(0), reader.GetDateTime(1), reader.GetString(2), Text(reader, 3), Int(reader, 4), Int(reader, 5),
                [Int(reader, 6), Int(reader, 7), Int(reader, 8), Int(reader, 9), Int(reader, 10)], reader.IsDBNull(11) ? null : reader.GetBoolean(11),
                Text(reader, 12), Text(reader, 13), Text(reader, 14), Text(reader, 15), Text(reader, 16), [], [], new Dictionary<int, string>());
        }

        var tallies = new List<FactionTally>();
        await using (var command = Sql.Command(connection, """
            SELECT faction_code, votes_for, votes_against, abstain, not_voting, absent FROM vote_faction_tallies WHERE vote_event_id = $1
            ORDER BY votes_for + votes_against + abstain + not_voting + absent DESC, faction_code NULLS LAST
            """, voteEventId))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                tallies.Add(new FactionTally(Int(reader, 0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5)));
            }
        }

        var roll = new List<RollCallEntry>();
        await using (var command = Sql.Command(connection, """
            SELECT r.rada_id, d.full_name, m.faction_code, r.faction_code, r.choice
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            JOIN deputies d ON d.rada_id = r.rada_id
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            WHERE r.vote_event_id = $1
            """, voteEventId))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                roll.Add(new RollCallEntry(reader.GetInt32(0), reader.GetString(1), Int(reader, 2), reader.GetInt16(3), reader.GetInt16(4)));
            }
        }

        return vote with { Tallies = tallies, RollCall = roll, FactionNames = await FactionNamesAsync(connection, cancellationToken) };
    }

    /// <summary>
    /// A deputy's votes (registrations excluded), filtered by bill family, dates and deciding votes, each with the
    /// faction at the moment and how it voted. With <paramref name="againstMajorityOnly"/> only the votes where the
    /// deputy's "for / not for" differed from the faction majority (<see cref="FactionMajority"/>).
    /// </summary>
    /// <returns><c>null</c> when no deputy page has this roll-call id.</returns>
    public async Task<DeputyVotesFacts?> GetDeputyVotesAsync(
        int radaId,
        string? familyKey,
        DateOnly? from,
        DateOnly? to,
        bool decidingOnly,
        bool againstMajorityOnly,
        bool ascending,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        int pageId;
        int[] radaIds;
        string name;
        await using (var owner = Sql.Command(connection, "SELECT rada_id, rada_ids, full_name FROM deputy_pages WHERE rada_ids @> ARRAY[$1]", radaId))
        await using (var reader = await owner.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            (pageId, radaIds, name) = (reader.GetInt32(0), reader.GetFieldValue<int[]>(1), reader.GetString(2));
        }

        const string Filter = """
            WHERE r.rada_id = ANY($1) AND v.kind IS DISTINCT FROM 'registration'
              AND ($2::text IS NULL OR q.family_key = $2) AND ($3::date IS NULL OR v.at >= $3) AND ($4::date IS NULL OR v.at < $4::date + 1)
              AND ($5 = false OR v.polarity <> 0)
            """;
        object?[] parameters = [radaIds, familyKey, from, to, decidingOnly];
        var order = ascending ? "ASC" : "DESC";

        // Whether a vote deviates is FactionMajority's rule, applied here and not repeated in SQL, so the deviations
        // need every vote of the filter; without them, the database counts and pages.
        int total;
        List<DeputyVoteFacts> votes;
        List<DeputyVoteFacts>? matching = null;
        if (againstMajorityOnly)
        {
            var all = await ReadVotesAsync(connection, Filter, order, parameters, limit: null, offset: 0, cancellationToken);
            matching = [.. all.Where(v => DeputyProjection.Verdict(v) == "against")];
            total = matching.Count;
            votes = [.. matching.Skip(offset).Take(limit)];
        }
        else
        {
            await using (var count = Sql.Command(connection, $"""
                SELECT count(*)::int FROM vote_records r JOIN vote_events v USING (vote_event_id) LEFT JOIN agenda_questions q ON q.question_id = v.question_id
                {Filter}
                """, parameters))
            {
                total = (int)(await count.ExecuteScalarAsync(cancellationToken))!;
            }

            votes = await ReadVotesAsync(connection, Filter, order, parameters, limit, offset, cancellationToken);
        }

        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = Sql.Command(connection, "SELECT family_key, title FROM bill_pages WHERE family_key = ANY($1) ORDER BY family_key",
            (object)votes.Select(v => v.FamilyKey).OfType<string>().Distinct().ToArray()))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                titles[reader.GetString(0)] = reader.GetString(1);
            }
        }

        return new DeputyVotesFacts(pageId, name, total, votes, titles, await FactionNamesAsync(connection, cancellationToken), matching);
    }

    /// <summary>Deputies by any name they carried, the closest first.</summary>
    public async Task<IReadOnlyList<DeputyFacts>> SearchDeputiesAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var query = text.Trim();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var factions = await FactionNamesAsync(connection, cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT p.rada_id, p.full_name, ARRAY(SELECT json_array_elements_text(p.payload->'other_names')), d.date_begin, d.date_end,
                   (p.payload->'faction_history'->-1->>'faction_code')::int, p.speeches
            FROM deputy_pages p JOIN deputies d USING (rada_id)
            WHERE $1 <% p.names OR p.names ILIKE '%' || $1 || '%'
            ORDER BY word_similarity($1, p.names) DESC, p.full_name, p.rada_id
            LIMIT $2
            """, query, limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var hits = new List<DeputyFacts>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var code = Int(reader, 5);
            hits.Add(new DeputyFacts(reader.GetInt32(0), reader.GetString(1), reader.GetFieldValue<string[]>(2), Date(reader, 3), Date(reader, 4),
                McpTerms.FactionName(factions, code), reader.GetInt32(6)));
        }

        return hits;
    }

    /// <summary>
    /// The paragraphs among <paramref name="segmentIds"/> that contain <paramref name="text"/> (any case; an apostrophe
    /// matches any apostrophe), each with its stage directions; all of them when the text is empty.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ParagraphText>> GetParagraphsAsync(IReadOnlyList<string> segmentIds, string? text, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT g.segment_id, g.text, coalesce(array_agg(n.text ORDER BY n.ord) FILTER (WHERE n.text IS NOT NULL), '{}')
            FROM segments g LEFT JOIN stage_notes n ON n.segment_id = g.segment_id
            WHERE g.segment_id = ANY($1) AND ($2::text IS NULL OR g.text ILIKE $2)
            GROUP BY g.segment_id, g.text
            """, (object)segmentIds.ToArray(), string.IsNullOrWhiteSpace(text) ? null : "%" + LikePattern(text.Trim()) + "%");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var paragraphs = new Dictionary<string, ParagraphText>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            paragraphs[reader.GetString(0)] = new ParagraphText(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<string[]>(2));
        }

        return paragraphs;
    }

    /// <summary>
    /// For each of <paramref name="segmentIds"/> that exists, every paragraph of the speech (the utterance) it belongs
    /// to, in order: where check_answer looks for a quote that is not in the paragraph cited for it.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<ParagraphText>>> GetSpeechParagraphsAsync(IReadOnlyList<string> segmentIds, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT c.segment_id, g.segment_id, g.text
            FROM segments c JOIN segments g ON g.utterance_id = c.utterance_id
            WHERE c.segment_id = ANY($1)
            ORDER BY c.segment_id, g.ord
            """, (object)segmentIds.ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var speeches = new Dictionary<string, List<ParagraphText>>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            var cited = reader.GetString(0);
            if (!speeches.TryGetValue(cited, out var paragraphs))
            {
                speeches[cited] = paragraphs = [];
            }

            paragraphs.Add(new ParagraphText(reader.GetString(1), reader.GetString(2), []));
        }

        return speeches.ToDictionary(s => s.Key, s => (IReadOnlyList<ParagraphText>)s.Value, StringComparer.Ordinal);
    }

    /// <summary>What the pages were built from and the period they cover.</summary>
    public async Task<McpDataInfo> GetDataInfoAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var snapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        string? edition = null;
        await using (var command = Sql.Command(connection, """
            SELECT DISTINCT ON (source) source, version, fetched_at, manifest->>'edition' FROM source_snapshots ORDER BY source, snapshot_id DESC
            """))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var (source, version, fetched) = (reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2));
                if (source == "parlamint")
                {
                    edition = Text(reader, 3);
                }

                snapshots[source] = source == "parlamint"
                    ? $"ParlaMint-UA {edition ?? "?"} ({version})"
                    : $"Rada open data fetched {fetched.UtcDateTime:yyyy-MM-dd} ({version})";
            }
        }

        await using var meta = Sql.Command(connection, """
            SELECT (SELECT pipeline_version FROM bill_pages ORDER BY built_at DESC LIMIT 1), (SELECT max(built_at) FROM bill_pages),
                   (SELECT min(debate_date) FROM speeches), (SELECT max(debate_date) FROM speeches),
                   (SELECT min(at)::date FROM vote_events), (SELECT max(at)::date FROM vote_events)
            """);
        await using var row = await meta.ExecuteReaderAsync(cancellationToken);
        await row.ReadAsync(cancellationToken);
        return new McpDataInfo(Text(row, 0), row.IsDBNull(1) ? null : row.GetFieldValue<DateTimeOffset>(1), snapshots, edition,
            Date(row, 2), Date(row, 3), Date(row, 4), Date(row, 5));
    }

    /// <summary>How much the data holds, for get_coverage.</summary>
    public async Task<(IReadOnlyDictionary<string, int> Counts, CoverageProjection.AnalysisCounts Analyses)> GetCountsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using (var command = Sql.Command(connection, """
            SELECT (SELECT count(*) FROM bill_pages)::int, (SELECT count(*) FROM bill_pages WHERE speeches > 0)::int, (SELECT count(*) FROM deputy_pages)::int,
                   (SELECT count(*) FROM speeches)::int, (SELECT count(*) FROM vote_events WHERE kind IS DISTINCT FROM 'registration')::int
            """))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            counts["bill_families"] = reader.GetInt32(0);
            counts["with_transcripts"] = reader.GetInt32(1);
            counts["votes_only"] = reader.GetInt32(0) - reader.GetInt32(1);
            counts["deputies"] = reader.GetInt32(2);
            counts["speeches"] = reader.GetInt32(3);
            counts["roll_call_votes"] = reader.GetInt32(4);
        }

        var models = new List<string>();
        int speeches;
        int bills;
        await using (var command = Sql.Command(connection, """
            SELECT coalesce(array_agg(DISTINCT a.payload->>'model'), '{}'), count(*)::int, count(DISTINCT d.family_key)::int
            FROM speech_analysis_pages a JOIN speeches s USING (speech_id) JOIN debates d USING (question_id, debate_date)
            WHERE a.payload->>'status' = 'ok'
            """))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            models.AddRange(reader.GetFieldValue<string[]>(0).Order(StringComparer.Ordinal));
            (speeches, bills) = (reader.GetInt32(1), reader.GetInt32(2));
        }

        return (counts, new CoverageProjection.AnalysisCounts(models, speeches, bills));
    }

    private static async Task<List<DeputyVoteFacts>> ReadVotesAsync(
        NpgsqlConnection connection, string filter, string order, object?[] parameters, int? limit, int offset, CancellationToken cancellationToken)
    {
        var votes = new List<DeputyVoteFacts>();
        await using var command = Sql.Command(connection, $"""
            SELECT r.vote_event_id, v.at, q.number, q.family_key, v.kind, v.polarity, r.choice, m.faction_code,
                   t.votes_for, t.votes_against, t.abstain, t.not_voting, t.absent
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            LEFT JOIN agenda_questions q ON q.question_id = v.question_id
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            LEFT JOIN vote_faction_tallies t ON t.vote_event_id = r.vote_event_id AND t.faction_code = m.faction_code
            {filter}
            ORDER BY r.vote_event_id {order}
            LIMIT $6::int OFFSET $7
            """, [.. parameters, limit, offset]);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var faction = reader.IsDBNull(8)
                ? null
                : new FactionVoteCounts(reader.GetInt32(8), reader.GetInt32(9), reader.GetInt32(10), reader.GetInt32(11), reader.GetInt32(12));
            votes.Add(new DeputyVoteFacts(reader.GetInt32(0), reader.GetDateTime(1), Text(reader, 2), Text(reader, 3), Text(reader, 4), Int(reader, 5),
                reader.GetInt16(6), Int(reader, 7), faction));
        }

        return votes;
    }

    private static async Task<IReadOnlyDictionary<int, string>> FactionNamesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var names = new Dictionary<int, string>();
        await using var command = Sql.Command(connection, "SELECT code, name FROM rada_factions");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            names[reader.GetInt16(0)] = FactionNames.ShortName(reader.GetString(1));
        }

        return names;
    }

    /// <summary>A number as the register writes it: «№ 5599», «5599-п3» → 5599, 5599-П3.</summary>
    private static string Normalize(string number) => BillQuery.Parse(number).Number ?? number.Trim();

    /// <summary>The text for ILIKE: its wildcards escaped, any apostrophe matching any apostrophe.</summary>
    private static string LikePattern(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c switch
            {
                '\\' or '%' or '_' => "\\" + c,
                '\'' or '’' or 'ʼ' or '`' => "_",
                _ => c.ToString(),
            });
        }

        return builder.ToString();
    }

    private static int? Int(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : Convert.ToInt32(reader.GetValue(ordinal), CultureInfo.InvariantCulture);

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateOnly? Date(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateOnly>(ordinal);
}
