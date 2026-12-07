using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Rada.Core.Bills;
using Rada.Core.Factions;
using Rada.Core.Mcp;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Data.Mcp;

/// <summary>A stored bill page found by any number of its family, before its payload is read.</summary>
public sealed record BillPageKey(string FamilyKey, DateTimeOffset BuiltAt);

/// <summary>
/// The reads of the MCP server that the site's <see cref="Pages.PagesStore"/> does not have (docs/en/plans/mcp.md §4): the roll
/// call of one vote, a deputy's votes on one bill, the paragraphs of speeches, a registered bill without a page, and
/// what the data covers. Read-only. A faction at a moment comes from faction_memberships, never from the portal's
/// code in vote_records. Lookups by a page's numbers or ids are LINQ (the provider writes <c>@&gt;</c>, which the GIN
/// index serves); the searches and the joins on a membership's time range are SQL, mapped by EF Core by column name.
/// </summary>
public sealed class McpStore(IDbContextFactory<RadaDbContext> contexts)
{
    // A deputy's votes: registrations excluded, filtered by bill family, dates and deciding votes.
    private const string DeputyVotesFilter = """
        WHERE r.rada_id = ANY(@rada_ids) AND v.kind IS DISTINCT FROM 'registration'
          AND (@family IS NULL OR q.family_key = @family) AND (@from IS NULL OR v.at >= @from) AND (@to IS NULL OR v.at < @to + 1)
          AND (@deciding = false OR v.polarity <> 0)
        """;

    private const string DeputyVotesSelect = $"""
        SELECT r.vote_event_id AS "VoteEventId", v.at AS "At", q.number AS "Number", q.family_key AS "FamilyKey", v.kind AS "Kind",
               v.polarity AS "Polarity", r.choice AS "Choice", m.faction_code AS "FactionCode",
               t.votes_for AS "VotesFor", t.votes_against AS "VotesAgainst", t.abstain AS "Abstain", t.not_voting AS "NotVoting", t.absent AS "Absent"
        FROM vote_records r
        JOIN vote_events v USING (vote_event_id)
        LEFT JOIN agenda_questions q ON q.question_id = v.question_id
        LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
        LEFT JOIN vote_faction_tallies t ON t.vote_event_id = r.vote_event_id AND t.faction_code = m.faction_code
        {DeputyVotesFilter}
        """;

    private const string DeputyVotesAscending = $"{DeputyVotesSelect} ORDER BY r.vote_event_id ASC LIMIT @limit OFFSET @offset";

    private const string DeputyVotesDescending = $"{DeputyVotesSelect} ORDER BY r.vote_event_id DESC LIMIT @limit OFFSET @offset";

    private const string DeputyVotesCount = $"""
        SELECT count(*)::int AS "Value" FROM vote_records r JOIN vote_events v USING (vote_event_id)
        LEFT JOIN agenda_questions q ON q.question_id = v.question_id
        {DeputyVotesFilter}
        """;

    private sealed record VoteFlat(
        int VoteEventId, DateTime At, string Title, string? Kind, short? Polarity, int? AmendmentNo, int? VotesFor, int? VotesAgainst, int? Abstain,
        int? NotVoting, int? Absent, bool? Adopted, string? AnchorSegmentId, string? Number, string? FamilyKey, string? Stage, string? TranscriptUrl);

    private sealed record RollFlat(int RadaId, string FullName, short? FactionCode, short PortalFactionCode, short Choice);

    private sealed record OwnerFlat(int RadaId, int[] RadaIds, string FullName);

    private sealed record DeputyVoteFlat(
        int VoteEventId, DateTime At, string? Number, string? FamilyKey, string? Kind, short? Polarity, short Choice, short? FactionCode,
        int? VotesFor, int? VotesAgainst, int? Abstain, int? NotVoting, int? Absent);

    private sealed record DeputyHitFlat(
        int RadaId, string FullName, string[] OtherNames, DateOnly? DateBegin, DateOnly? DateEnd, int? FactionCode, int Speeches);

    private sealed record ParagraphFlat(string SegmentId, string Text, string[] Notes);

    private sealed record SnapshotFlat(string Source, string Version, DateTimeOffset FetchedAt, string? Edition);

    private sealed record MetaFlat(
        string? PipelineVersion, DateTimeOffset? BuiltAt, DateOnly? FirstSpeech, DateOnly? LastSpeech, DateOnly? FirstVote, DateOnly? LastVote);

    private sealed record CountsFlat(int BillFamilies, int WithTranscripts, int Deputies, int Speeches, int RollCallVotes);

    private sealed record AnalysisCountsFlat(string[] Models, int Speeches, int Bills);

    /// <summary>The page of the family a number belongs to (any member's number, however typed), without its payload.</summary>
    public async Task<BillPageKey?> FindBillPageAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var normalized = Normalize(number);
        return await db.BillPages
            .Where(b => b.Numbers.Contains(normalized))
            .Select(b => new BillPageKey(b.FamilyKey, b.BuiltAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The stored JSON of a family's page.</summary>
    public async Task<string?> GetBillPayloadAsync(string familyKey, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.BillPages.Where(b => b.FamilyKey == familyKey).Select(b => b.Payload).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The family whose page holds a debate of this agenda question.</summary>
    public async Task<string?> FamilyOfQuestionAsync(long questionId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (
            from d in db.Debates
            join b in db.BillPages on d.FamilyKey equals b.FamilyKey
            where d.QuestionId == questionId
            orderby d.DebateDate
            select d.FamilyKey)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>A bill as the register has it, for a "not found" that says what is known.</summary>
    public async Task<RegisteredBill?> GetRegisteredBillAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var normalized = Normalize(number);
        return await db.Bills
            .Where(b => b.Number == normalized)
            .OrderBy(b => b.BillId)
            .Select(b => new RegisteredBill(b.Number, b.RegisteredAt, b.Initiator, b.Title, b.SourceUrl))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// One vote with its result by faction and its roll call, each deputy with the faction of their official
    /// membership at the moment of the vote.
    /// </summary>
    public async Task<VoteFacts?> GetVoteAsync(int voteEventId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var v = (await db.Database.SqlQuery<VoteFlat>($"""
            SELECT v.vote_event_id AS "VoteEventId", v.at AS "At", v.title AS "Title", v.kind AS "Kind", v.polarity AS "Polarity",
                   v.amendment_no AS "AmendmentNo", v.votes_for AS "VotesFor", v.votes_against AS "VotesAgainst", v.abstain AS "Abstain",
                   v.not_voting AS "NotVoting", v.absent AS "Absent", v.adopted AS "Adopted", v.anchor_segment_id AS "AnchorSegmentId",
                   q.number AS "Number", q.family_key AS "FamilyKey",
                   (SELECT d.stage FROM debates d WHERE d.question_id = v.question_id AND d.debate_date = v.at::date) AS "Stage",
                   (SELECT s.source_url FROM segments g JOIN utterances u USING (utterance_id) JOIN sittings s USING (sitting_id)
                    WHERE g.segment_id = v.anchor_segment_id) AS "TranscriptUrl"
            FROM vote_events v LEFT JOIN agenda_questions q USING (question_id)
            WHERE v.vote_event_id = {voteEventId}
            """).ToListAsync(cancellationToken)).FirstOrDefault();
        if (v is null)
        {
            return null;
        }

        var tallies = await db.VoteFactionTallies
            .Where(t => t.VoteEventId == voteEventId)
            .OrderByDescending(t => t.VotesFor + t.VotesAgainst + t.Abstain + t.NotVoting + t.Absent)
            .ThenBy(t => t.FactionCode == null).ThenBy(t => t.FactionCode)
            .Select(t => new FactionTally(t.FactionCode, t.VotesFor, t.VotesAgainst, t.Abstain, t.NotVoting, t.Absent))
            .ToListAsync(cancellationToken);

        var roll = await db.Database.SqlQuery<RollFlat>($"""
            SELECT r.rada_id AS "RadaId", d.full_name AS "FullName", m.faction_code AS "FactionCode", r.faction_code AS "PortalFactionCode",
                   r.choice AS "Choice"
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            JOIN deputies d ON d.rada_id = r.rada_id
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            WHERE r.vote_event_id = {voteEventId}
            """).ToListAsync(cancellationToken);

        return new VoteFacts(v.VoteEventId, v.At, v.Title, v.Kind, v.Polarity, v.AmendmentNo, [v.VotesFor, v.VotesAgainst, v.Abstain, v.NotVoting, v.Absent],
            v.Adopted, v.AnchorSegmentId, v.Number, v.FamilyKey, v.Stage, v.TranscriptUrl, tallies,
            [.. roll.Select(r => new RollCallEntry(r.RadaId, r.FullName, r.FactionCode, r.PortalFactionCode, r.Choice))],
            await FactionNamesAsync(db, cancellationToken));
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
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var owner = await db.DeputyPages
            .Where(d => d.RadaIds.Contains(radaId))
            .Select(d => new OwnerFlat(d.RadaId, d.RadaIds, d.FullName))
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return null;
        }

        NpgsqlParameter[] Filter() =>
        [
            new("rada_ids", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = owner.RadaIds },
            new("family", NpgsqlDbType.Text) { Value = (object?)familyKey ?? DBNull.Value },
            new("from", NpgsqlDbType.Date) { Value = from is { } f ? f : DBNull.Value },
            new("to", NpgsqlDbType.Date) { Value = to is { } t ? t : DBNull.Value },
            new("deciding", NpgsqlDbType.Boolean) { Value = decidingOnly },
        ];
        var sql = ascending ? DeputyVotesAscending : DeputyVotesDescending;

        // Whether a vote deviates is FactionMajority's rule, applied here and not repeated in SQL, so the deviations
        // need every vote of the filter; without them, the database counts and pages.
        int total;
        List<DeputyVoteFacts> votes;
        List<DeputyVoteFacts>? matching = null;
        if (againstMajorityOnly)
        {
            var all = await ReadVotesAsync(db, sql, Filter(), limit: null, offset: 0, cancellationToken);
            matching = [.. all.Where(v => DeputyProjection.Verdict(v) == "against")];
            total = matching.Count;
            votes = [.. matching.Skip(offset).Take(limit)];
        }
        else
        {
            total = (await db.Database.SqlQueryRaw<int>(DeputyVotesCount, Filter()).ToListAsync(cancellationToken))[0];
            votes = await ReadVotesAsync(db, sql, Filter(), limit, offset, cancellationToken);
        }

        var families = votes.Select(v => v.FamilyKey).OfType<string>().Distinct().ToArray();
        var titles = await db.BillPages
            .Where(b => families.Contains(b.FamilyKey))
            .Select(b => new { b.FamilyKey, b.Title })
            .ToDictionaryAsync(b => b.FamilyKey, b => b.Title, StringComparer.Ordinal, cancellationToken);

        return new DeputyVotesFacts(owner.RadaId, owner.FullName, total, votes, titles, await FactionNamesAsync(db, cancellationToken), matching);
    }

    /// <summary>Deputies by any name they carried, the closest first.</summary>
    public async Task<IReadOnlyList<DeputyFacts>> SearchDeputiesAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var query = text.Trim();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var factions = await FactionNamesAsync(db, cancellationToken);
        var hits = await db.Database.SqlQuery<DeputyHitFlat>($"""
            SELECT p.rada_id AS "RadaId", p.full_name AS "FullName", ARRAY(SELECT json_array_elements_text(p.payload->'other_names')) AS "OtherNames",
                   d.date_begin AS "DateBegin", d.date_end AS "DateEnd", (p.payload->'faction_history'->-1->>'faction_code')::int AS "FactionCode",
                   p.speeches AS "Speeches"
            FROM deputy_pages p JOIN deputies d USING (rada_id)
            WHERE {query} <% p.names OR p.names ILIKE '%' || {query} || '%'
            ORDER BY word_similarity({query}, p.names) DESC, p.full_name, p.rada_id
            LIMIT {limit}
            """).ToListAsync(cancellationToken);
        return [.. hits.Select(h => new DeputyFacts(h.RadaId, h.FullName, h.OtherNames, h.DateBegin, h.DateEnd,
            McpTerms.FactionName(factions, h.FactionCode), h.Speeches))];
    }

    /// <summary>
    /// The paragraphs among <paramref name="segmentIds"/> that contain <paramref name="text"/> (any case; an apostrophe
    /// matches any apostrophe), each with its stage directions; all of them when the text is empty.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ParagraphText>> GetParagraphsAsync(IReadOnlyList<string> segmentIds, string? text, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var ids = segmentIds.ToArray();
        var pattern = string.IsNullOrWhiteSpace(text) ? null : "%" + LikePattern(text.Trim()) + "%";
        var rows = await db.Database.SqlQuery<ParagraphFlat>($"""
            SELECT g.segment_id AS "SegmentId", g.text AS "Text",
                   coalesce(array_agg(n.text ORDER BY n.ord) FILTER (WHERE n.text IS NOT NULL), ARRAY[]::text[]) AS "Notes"
            FROM segments g LEFT JOIN stage_notes n ON n.segment_id = g.segment_id
            WHERE g.segment_id = ANY({ids}) AND ({pattern}::text IS NULL OR g.text ILIKE {pattern}::text)
            GROUP BY g.segment_id, g.text
            """).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.SegmentId, r => new ParagraphText(r.SegmentId, r.Text, r.Notes), StringComparer.Ordinal);
    }

    /// <summary>
    /// For each of <paramref name="segmentIds"/> that exists, every paragraph of the speech (the utterance) it belongs
    /// to, in order: where check_answer looks for a quote that is not in the paragraph cited for it.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<ParagraphText>>> GetSpeechParagraphsAsync(IReadOnlyList<string> segmentIds, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var ids = segmentIds.ToArray();
        var rows = await (
            from c in db.Segments
            join g in db.Segments on c.UtteranceId equals g.UtteranceId
            where ids.Contains(c.SegmentId)
            orderby c.SegmentId, g.Ord
            select new { Cited = c.SegmentId, g.SegmentId, g.Text })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.Cited, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ParagraphText>)[.. g.Select(r => new ParagraphText(r.SegmentId, r.Text, []))], StringComparer.Ordinal);
    }

    /// <summary>What the pages were built from and the period they cover.</summary>
    public async Task<McpDataInfo> GetDataInfoAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var snapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        string? edition = null;
        var rows = await db.Database.SqlQuery<SnapshotFlat>($"""
            SELECT DISTINCT ON (source) source AS "Source", version AS "Version", fetched_at AS "FetchedAt", manifest->>'edition' AS "Edition"
            FROM source_snapshots ORDER BY source, snapshot_id DESC
            """).ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            if (row.Source == "parlamint")
            {
                edition = row.Edition;
            }

            snapshots[row.Source] = row.Source == "parlamint"
                ? $"ParlaMint-UA {edition ?? "?"} ({row.Version})"
                : $"Rada open data fetched {row.FetchedAt.UtcDateTime:yyyy-MM-dd} ({row.Version})";
        }

        var meta = (await db.Database.SqlQuery<MetaFlat>($"""
            SELECT (SELECT pipeline_version FROM bill_pages ORDER BY built_at DESC LIMIT 1) AS "PipelineVersion",
                   (SELECT max(built_at) FROM bill_pages) AS "BuiltAt",
                   (SELECT min(debate_date) FROM speeches) AS "FirstSpeech", (SELECT max(debate_date) FROM speeches) AS "LastSpeech",
                   (SELECT min(at)::date FROM vote_events) AS "FirstVote", (SELECT max(at)::date FROM vote_events) AS "LastVote"
            """).ToListAsync(cancellationToken))[0];
        return new McpDataInfo(meta.PipelineVersion, meta.BuiltAt, snapshots, edition, meta.FirstSpeech, meta.LastSpeech, meta.FirstVote, meta.LastVote);
    }

    /// <summary>How much the data holds, for get_coverage.</summary>
    public async Task<(IReadOnlyDictionary<string, int> Counts, CoverageProjection.AnalysisCounts Analyses)> GetCountsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var c = (await db.Database.SqlQuery<CountsFlat>($"""
            SELECT (SELECT count(*) FROM bill_pages)::int AS "BillFamilies", (SELECT count(*) FROM bill_pages WHERE speeches > 0)::int AS "WithTranscripts",
                   (SELECT count(*) FROM deputy_pages)::int AS "Deputies", (SELECT count(*) FROM speeches)::int AS "Speeches",
                   (SELECT count(*) FROM vote_events WHERE kind IS DISTINCT FROM 'registration')::int AS "RollCallVotes"
            """).ToListAsync(cancellationToken))[0];
        var counts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["bill_families"] = c.BillFamilies,
            ["with_transcripts"] = c.WithTranscripts,
            ["votes_only"] = c.BillFamilies - c.WithTranscripts,
            ["deputies"] = c.Deputies,
            ["speeches"] = c.Speeches,
            ["roll_call_votes"] = c.RollCallVotes,
        };

        var a = (await db.Database.SqlQuery<AnalysisCountsFlat>($"""
            SELECT coalesce(array_agg(DISTINCT p.payload->>'model'), ARRAY[]::text[]) AS "Models", count(*)::int AS "Speeches",
                   count(DISTINCT d.family_key)::int AS "Bills"
            FROM speech_analysis_pages p JOIN speeches s USING (speech_id) JOIN debates d USING (question_id, debate_date)
            WHERE p.payload->>'status' = 'ok'
            """).ToListAsync(cancellationToken))[0];
        return (counts, new CoverageProjection.AnalysisCounts([.. a.Models.Order(StringComparer.Ordinal)], a.Speeches, a.Bills));
    }

    private static async Task<List<DeputyVoteFacts>> ReadVotesAsync(
        RadaDbContext db, string sql, NpgsqlParameter[] filter, int? limit, int offset, CancellationToken cancellationToken)
    {
        NpgsqlParameter[] parameters =
        [
            .. filter,
            new("limit", NpgsqlDbType.Integer) { Value = (object?)limit ?? DBNull.Value },
            new("offset", NpgsqlDbType.Integer) { Value = offset },
        ];
        var rows = await db.Database.SqlQueryRaw<DeputyVoteFlat>(sql, parameters).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new DeputyVoteFacts(r.VoteEventId, r.At, r.Number, r.FamilyKey, r.Kind, r.Polarity, r.Choice, r.FactionCode,
            r.VotesFor is null ? null : new FactionVoteCounts(r.VotesFor.Value, r.VotesAgainst!.Value, r.Abstain!.Value, r.NotVoting!.Value, r.Absent!.Value)))];
    }

    private static async Task<IReadOnlyDictionary<int, string>> FactionNamesAsync(RadaDbContext db, CancellationToken cancellationToken) =>
        (await db.RadaFactions.Select(f => new { f.Code, f.Name }).ToListAsync(cancellationToken))
            .ToDictionary(f => (int)f.Code, f => FactionNames.ShortName(f.Name));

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
}
