using System.Text.Json;
using Npgsql;
using Rada.Core.Bills;
using Rada.Core.Factions;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Data.Pages;

/// <summary>A stored page as the API serves it: the JSON text and when it was built.</summary>
public sealed record StoredPage(string Key, DateTimeOffset BuiltAt, string Json);

/// <summary>Which of a deputy's votes to list.</summary>
/// <param name="KeyOnly">Only the votes that decide a bill (polarity + or −).</param>
/// <param name="DeviationsOnly">Only the votes where the deputy's "за / не за" differed from the faction majority.</param>
public sealed record VoteFilter(bool KeyOnly, bool DeviationsOnly);

/// <summary>Read side of the API: stored pages, search, and the few views built on request.</summary>
public sealed class PagesStore(NpgsqlDataSource dataSource)
{
    /// <summary>The page of the family a registration number belongs to; any member's number finds it.</summary>
    public async Task<StoredPage?> GetBillPageAsync(string number, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await PageAsync(connection, "SELECT family_key, built_at, payload::text FROM bill_pages WHERE numbers @> ARRAY[$1]", cancellationToken, number);
    }

    /// <summary>
    /// Families by number (exact member number or family) and by title words (trigram word
    /// similarity, or a substring); an empty query lists the most recently debated families.
    /// </summary>
    public async Task<IReadOnlyList<BillSearchHit>> SearchBillsAsync(BillQuery query, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = query.Text.Length == 0
            ? Sql.Command(connection, """
                SELECT family_key, title, numbers, last_date, debates, speeches FROM bill_pages ORDER BY last_date DESC, family_key LIMIT $1
                """, limit)
            : Sql.Command(connection, """
                SELECT family_key, title, numbers, last_date, debates, speeches
                FROM bill_pages
                WHERE numbers @> ARRAY[$2::text] OR family_key = $3 OR $1 <% title OR title ILIKE '%' || $1 || '%'
                ORDER BY (numbers @> ARRAY[$2::text]) DESC, (family_key = $3) DESC, word_similarity($1, title) DESC, last_date DESC
                LIMIT $4
                """, query.Text, (object?)query.Number ?? DBNull.Value, (object?)query.FamilyKey ?? DBNull.Value, limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var hits = new List<BillSearchHit>();
        while (await reader.ReadAsync(cancellationToken))
        {
            hits.Add(new BillSearchHit(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<string[]>(2), reader.GetFieldValue<DateOnly>(3),
                reader.GetInt32(4), reader.GetInt32(5)));
        }

        return hits;
    }

    /// <summary>
    /// The families whose speeches the pages show a valid analysis of the model for, the most analysed first: the
    /// showcase of the home page. Votes are counted on the stored page, so the number is the one the page shows.
    /// </summary>
    public async Task<IReadOnlyList<AnalysedBill>> GetAnalysedBillsAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            WITH analysed AS (
                SELECT d.family_key, count(*)::int AS speeches
                FROM speech_analysis_pages a
                JOIN speeches s USING (speech_id)
                JOIN debates d USING (question_id, debate_date)
                WHERE a.payload->>'status' = 'ok'
                GROUP BY d.family_key
            )
            SELECT b.family_key, b.title, b.last_date, b.debates, b.speeches,
                   (SELECT coalesce(sum(json_array_length(st->'votes')), 0)::int FROM json_array_elements(b.payload->'stages') st),
                   a.speeches
            FROM analysed a JOIN bill_pages b USING (family_key)
            ORDER BY a.speeches DESC, b.last_date DESC, b.family_key
            LIMIT $1
            """, limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var bills = new List<AnalysedBill>();
        while (await reader.ReadAsync(cancellationToken))
        {
            bills.Add(new AnalysedBill(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateOnly>(2), reader.GetInt32(3), reader.GetInt32(4),
                reader.GetInt32(5), reader.GetInt32(6)));
        }

        return bills;
    }

    /// <summary>The page of a deputy; the older roll-call id of a deputy who changed surname finds it too.</summary>
    public async Task<StoredPage?> GetDeputyPageAsync(int radaId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await PageAsync(connection, "SELECT rada_id::text, built_at, payload::text FROM deputy_pages WHERE rada_ids @> ARRAY[$1]", cancellationToken, radaId);
    }

    /// <summary>Deputies by any name they carried; an empty query lists all of them by name.</summary>
    public async Task<IReadOnlyList<DeputySearchHit>> SearchDeputiesAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var query = text.Trim();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var factions = await FactionsAsync(connection, cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT rada_id, full_name, names, speeches, (payload->'faction_history'->-1->>'faction_code')::int
            FROM deputy_pages
            WHERE $1 = '' OR $1 <% names OR names ILIKE '%' || $1 || '%'
            ORDER BY CASE WHEN $1 = '' THEN 0 ELSE word_similarity($1, names) END DESC, full_name
            LIMIT $2
            """, query, limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var hits = new List<DeputySearchHit>();
        while (await reader.ReadAsync(cancellationToken))
        {
            int? code = reader.IsDBNull(4) ? null : reader.GetInt32(4);
            hits.Add(new DeputySearchHit(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), code,
                code is { } c && factions.TryGetValue(c, out var f) ? FactionNames.ShortName(f.Name) : null));
        }

        return hits;
    }

    /// <summary>
    /// One page of a deputy's votes (not registrations), newest first, each compared with the
    /// majority of the deputy's faction at the time (<see cref="FactionMajority"/>).
    /// </summary>
    public async Task<DeputyVoteList?> GetDeputyVotesAsync(int radaId, VoteFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        int pageId;
        int[] radaIds;
        await using (var owner = Sql.Command(connection, "SELECT rada_id, rada_ids FROM deputy_pages WHERE rada_ids @> ARRAY[$1]", radaId))
        await using (var reader = await owner.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            (pageId, radaIds) = (reader.GetInt32(0), reader.GetFieldValue<int[]>(1));
        }

        // Vote ids grow with time (no exception in the data), so "newest first" is the id order and
        // the database can stop after one page. Only deviations need every vote: whether a vote
        // deviates is FactionMajority's rule, applied here and not repeated in SQL.
        int total;
        List<DeputyVoteRow> shown;
        if (filter.DeviationsOnly)
        {
            var deviations = (await ReadDeputyVotesAsync(connection, radaIds, filter.KeyOnly, limit: null, offset: 0, cancellationToken))
                .Where(v => v.Verdict == FactionVerdict.AgainstMajority)
                .ToList();
            total = deviations.Count;
            shown = [.. deviations.Skip((page - 1) * pageSize).Take(pageSize)];
        }
        else
        {
            await using (var count = Sql.Command(connection, """
                SELECT count(*)::int FROM vote_records r JOIN vote_events v USING (vote_event_id)
                WHERE r.rada_id = ANY($1) AND v.kind IS DISTINCT FROM 'registration' AND ($2 = false OR v.polarity <> 0)
                """, radaIds, filter.KeyOnly))
            {
                total = (int)(await count.ExecuteScalarAsync(cancellationToken))!;
            }

            shown = await ReadDeputyVotesAsync(connection, radaIds, filter.KeyOnly, pageSize, (page - 1) * pageSize, cancellationToken);
        }

        var details = new Dictionary<int, (DateTime At, string Title, string? Kind, string? FamilyKey, string? Number, bool HasPage)>();
        await using (var command = Sql.Command(connection, """
            SELECT v.vote_event_id, v.at, v.title, v.kind, q.family_key, q.number, EXISTS (SELECT 1 FROM bill_pages b WHERE b.family_key = q.family_key)
            FROM vote_events v LEFT JOIN agenda_questions q USING (question_id)
            WHERE v.vote_event_id = ANY($1)
            """, (object)shown.Select(v => v.VoteEventId).ToArray()))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                details[reader.GetInt32(0)] = (reader.GetDateTime(1), reader.GetString(2), Text(reader, 3), Text(reader, 4), Text(reader, 5), reader.GetBoolean(6));
            }
        }

        var factions = await FactionsAsync(connection, cancellationToken);
        return new DeputyVoteList(
            pageId,
            filter.KeyOnly,
            filter.DeviationsOnly,
            total,
            page,
            pageSize,
            [.. shown.Select(v =>
            {
                var d = details[v.VoteEventId];
                return new DeputyVoteItem(v.VoteEventId, d.At, d.Title, d.Kind, v.Polarity, d.FamilyKey, d.Number, d.HasPage, VoteChoice.Name(v.Choice),
                    v.FactionCode, v.Faction?.For, v.Faction?.Present, Verdict(v.Verdict), Sources.Vote);
            })],
            PageBuilder.FactionList(shown.Select(v => v.FactionCode).OfType<int>(), factions));
    }

    /// <summary>A speech in full: every paragraph as said, with the stage directions inside it apart.</summary>
    public async Task<SpeechText?> GetSpeechAsync(string speechId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT s.speech_id, s.debate_date, s.question_id, q.title, d.family_key, d.number, d.stage, s.speech_type, s.amendment_no, s.words,
                   s.person_id, p.full_name, s.segment_ids, s.utterance_ids,
                   (SELECT min(u.started_at) FROM utterances u WHERE u.utterance_id = ANY(s.utterance_ids)),
                   (SELECT a.payload::text FROM speech_analysis_pages a WHERE a.speech_id = s.speech_id)
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN agenda_questions q USING (question_id)
            JOIN persons p USING (person_id)
            WHERE s.speech_id = $1
            """, speechId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var (date, questionId, questionTitle) = (reader.GetFieldValue<DateOnly>(1), reader.GetInt64(2), reader.GetString(3));
        var (familyKey, number, stage, speechType) = (Text(reader, 4), Text(reader, 5), reader.GetString(6), reader.GetString(7));
        var (amendmentNo, words, personId, name) = (reader.GetInt32(8), reader.GetInt32(9), reader.GetString(10), reader.GetString(11));
        var (segmentIds, utteranceIds) = (reader.GetFieldValue<string[]>(12), reader.GetFieldValue<string[]>(13));
        DateTime? at = reader.IsDBNull(14) ? null : reader.GetDateTime(14);
        var analysis = reader.IsDBNull(15) ? null : JsonSerializer.Deserialize(reader.GetString(15), PagesJson.Compact.SpeechAnalysisPage);
        await reader.CloseAsync();

        var paragraphs = new List<SpeechParagraph>();
        await using (var text = Sql.Command(connection, """
            SELECT g.segment_id, g.lang, g.started_at, g.text,
                   coalesce(array_agg(n.text ORDER BY n.ord) FILTER (WHERE n.text IS NOT NULL), '{}')
            FROM unnest($1::text[]) WITH ORDINALITY AS x(segment_id, i)
            JOIN segments g USING (segment_id)
            LEFT JOIN stage_notes n ON n.segment_id = g.segment_id
            GROUP BY x.i, g.segment_id, g.lang, g.started_at, g.text
            ORDER BY x.i
            """, (object)segmentIds))
        await using (var rows = await text.ExecuteReaderAsync(cancellationToken))
        {
            while (await rows.ReadAsync(cancellationToken))
            {
                paragraphs.Add(new SpeechParagraph(rows.GetString(0), rows.GetString(1), rows.IsDBNull(2) ? null : rows.GetDateTime(2), rows.GetString(3),
                    rows.GetFieldValue<string[]>(4)));
            }
        }

        var sittings = new List<SittingLink>();
        await using (var links = Sql.Command(connection, """
            SELECT DISTINCT s.sitting_id, s.source_url FROM utterances u JOIN sittings s USING (sitting_id) WHERE u.utterance_id = ANY($1) ORDER BY 1
            """, (object)utteranceIds))
        await using (var rows = await links.ExecuteReaderAsync(cancellationToken))
        {
            while (await rows.ReadAsync(cancellationToken))
            {
                sittings.Add(new SittingLink(rows.GetString(0), Text(rows, 1), Sources.ParlaMint));
            }
        }

        var speaker = await SpeakerAsync(connection, personId, name, date, at, cancellationToken);
        var factions = await FactionsAsync(connection, cancellationToken);
        return new SpeechText(speechId, date, questionId, questionTitle, familyKey, number, stage, speechType, amendmentNo > 0 ? amendmentNo : null, words,
            speaker, sittings, paragraphs, PageBuilder.FactionList(speaker.FactionCode is { } code ? [code] : [], factions), Sources.ParlaMint, analysis);
    }

    /// <summary>What the pages were built from and what they cover.</summary>
    public async Task<SiteMeta> GetMetaAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var snapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = Sql.Command(connection, "SELECT DISTINCT ON (source) source, version FROM source_snapshots ORDER BY source, snapshot_id DESC"))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                snapshots[reader.GetString(0)] = reader.GetString(1);
            }
        }

        await using var meta = Sql.Command(connection, """
            SELECT (SELECT pipeline_version FROM bill_pages ORDER BY built_at DESC LIMIT 1), (SELECT max(built_at) FROM bill_pages),
                   (SELECT count(*) FROM bill_pages)::int, (SELECT count(*) FROM deputy_pages)::int,
                   (SELECT min(debate_date) FROM speeches), (SELECT max(debate_date) FROM speeches),
                   (SELECT min(at)::date FROM vote_events), (SELECT max(at)::date FROM vote_events)
            """);
        await using var row = await meta.ExecuteReaderAsync(cancellationToken);
        await row.ReadAsync(cancellationToken);
        return new SiteMeta(Text(row, 0), row.IsDBNull(1) ? null : row.GetFieldValue<DateTimeOffset>(1), snapshots, row.GetInt32(2), row.GetInt32(3),
            Date(row, 4), Date(row, 5), Date(row, 6), Date(row, 7), "docs/en/reports/data-quality.md");
    }

    private sealed record DeputyVoteRow(int VoteEventId, int? Polarity, int Choice, int? FactionCode, FactionVoteCounts? Faction, FactionVerdict Verdict);

    /// <summary>
    /// A deputy's votes, newest first, with the faction at the time and how it voted. The ids come as
    /// a parameter, not joined from deputy_pages: the planner then estimates the row count right, and
    /// the covering index (0008) keeps it an index-only scan.
    /// </summary>
    private static async Task<List<DeputyVoteRow>> ReadDeputyVotesAsync(
        NpgsqlConnection connection, int[] radaIds, bool keyOnly, int? limit, int offset, CancellationToken cancellationToken)
    {
        var votes = new List<DeputyVoteRow>();
        await using var command = Sql.Command(connection, """
            SELECT r.vote_event_id, v.polarity, r.choice, m.faction_code,
                   t.votes_for, t.votes_against, t.abstain, t.not_voting, t.absent
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            LEFT JOIN vote_faction_tallies t ON t.vote_event_id = r.vote_event_id AND t.faction_code = m.faction_code
            WHERE r.rada_id = ANY($1) AND v.kind IS DISTINCT FROM 'registration' AND ($2 = false OR v.polarity <> 0)
            ORDER BY r.vote_event_id DESC
            LIMIT $3::int OFFSET $4
            """, radaIds, keyOnly, (object?)limit ?? DBNull.Value, offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            int? code = reader.IsDBNull(3) ? null : reader.GetInt16(3);
            var faction = reader.IsDBNull(4) ? null : new FactionVoteCounts(reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8));
            var choice = reader.GetInt16(2);
            var verdict = code is { } c && faction is not null ? FactionMajority.Compare(choice, c, faction) : FactionVerdict.NotCounted;
            votes.Add(new DeputyVoteRow(reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetInt16(1), choice, code, faction, verdict));
        }

        return votes;
    }

    private static async Task<SpeakerRef> SpeakerAsync(NpgsqlConnection connection, string personId, string name, DateOnly date, DateTime? at, CancellationToken cancellationToken)
    {
        var links = new List<PersonLinkRow>();
        var mandates = new List<Mandate>();
        await using (var command = Sql.Command(connection, """
            SELECT l.rada_id, l.method, d.date_begin, d.date_end FROM person_links l JOIN deputies d USING (rada_id) WHERE l.person_id = $1
            """, personId))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                links.Add(new PersonLinkRow(personId, reader.GetInt32(0), reader.GetString(1)));
                mandates.Add(new Mandate(reader.GetInt32(0), Date(reader, 2), Date(reader, 3)));
            }
        }

        var radaIds = links.Select(l => l.RadaId).ToArray();
        var memberships = new List<FactionMembership>();
        int? deputyPage = null;
        if (radaIds.Length > 0)
        {
            await using (var command = Sql.Command(connection, "SELECT rada_id, faction_code, from_at, to_at FROM faction_memberships WHERE rada_id = ANY($1)", (object)radaIds))
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    memberships.Add(new FactionMembership(reader.GetInt32(0), reader.GetInt16(1), reader.GetDateTime(2), reader.IsDBNull(3) ? null : reader.GetDateTime(3)));
                }
            }

            await using var page = Sql.Command(connection, "SELECT rada_id FROM deputy_pages WHERE rada_ids && $1", (object)radaIds);
            deputyPage = await page.ExecuteScalarAsync(cancellationToken) as int?;
        }

        return PageBuilder.Speaker(personId, name, links, deputyPage, new FactionTimeline(memberships, mandates), date, at);
    }

    private static async Task<Dictionary<int, Faction>> FactionsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var factions = new Dictionary<int, Faction>();
        await using var command = Sql.Command(connection, "SELECT code, name, kind FROM rada_factions");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            factions[reader.GetInt16(0)] = new Faction(reader.GetInt16(0), reader.GetString(1), Enum.Parse<FactionKind>(reader.GetString(2), ignoreCase: true));
        }

        return factions;
    }

    private static async Task<StoredPage?> PageAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken, params object?[] parameters)
    {
        await using var command = Sql.Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new StoredPage(reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2))
            : null;
    }

    private static string Verdict(FactionVerdict verdict) => verdict switch
    {
        FactionVerdict.WithMajority => "with",
        FactionVerdict.AgainstMajority => "against",
        _ => "not_counted",
    };

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateOnly? Date(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateOnly>(ordinal);
}
