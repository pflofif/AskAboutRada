using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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

/// <summary>
/// Read side of the API: stored pages, search, and the few views built on request. Lookups by a page's numbers or ids
/// are LINQ: the provider writes an array's Contains as <c>@&gt;</c> and an overlap as <c>&amp;&amp;</c>, which the GIN indexes
/// serve. The searches (trigram <c>&lt;%</c>), a deputy's votes (a tuned plan) and a speech's paragraphs
/// (<c>WITH ORDINALITY</c>) are SQL, mapped by EF Core by column name.
/// </summary>
public sealed class PagesStore(IDbContextFactory<RadaDbContext> contexts)
{
    private sealed record BillHitFlat(string FamilyKey, string Title, string[] Numbers, DateOnly LastDate, int Debates, int Speeches);

    private sealed record DeputyHitFlat(int RadaId, string FullName, string Names, int Speeches, int? FactionCode);

    private sealed record OwnerFlat(int RadaId, int[] RadaIds);

    private sealed record DeputyVoteFlat(
        int VoteEventId, short? Polarity, short Choice, short? FactionCode, int? VotesFor, int? VotesAgainst, int? Abstain, int? NotVoting, int? Absent);

    private sealed record SpeechFlat(
        string SpeechId, DateOnly DebateDate, long QuestionId, string QuestionTitle, string? FamilyKey, string? Number, string Stage,
        string SpeechType, int AmendmentNo, int Words, string PersonId, string FullName, string[] SegmentIds, string[] UtteranceIds,
        DateTime? At, string? Analysis);

    private sealed record ParagraphFlat(string SegmentId, string Lang, DateTime? StartedAt, string Text, string[] Notes);

    private sealed record SnapshotFlat(string Source, string Version);

    private sealed record MetaFlat(
        string? PipelineVersion, DateTimeOffset? BuiltAt, int BillPages, int DeputyPages, DateOnly? FirstSpeech, DateOnly? LastSpeech,
        DateOnly? FirstVote, DateOnly? LastVote);

    /// <summary>The page of the family a registration number belongs to; any member's number finds it.</summary>
    public async Task<StoredPage?> GetBillPageAsync(string number, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.BillPages
            .Where(b => b.Numbers.Contains(number))
            .Select(b => new StoredPage(b.FamilyKey, b.BuiltAt, b.Payload))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Families by number (exact member number or family) and by title words (trigram word
    /// similarity, or a substring); an empty query lists the most recently debated families.
    /// </summary>
    public async Task<IReadOnlyList<BillSearchHit>> SearchBillsAsync(BillQuery query, int limit, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var hits = query.Text.Length == 0
            ? await db.BillPages
                .OrderByDescending(b => b.LastDate).ThenBy(b => b.FamilyKey)
                .Take(limit)
                .Select(b => new BillHitFlat(b.FamilyKey, b.Title, b.Numbers, b.LastDate, b.Debates, b.Speeches))
                .ToListAsync(cancellationToken)
            : await db.Database.SqlQuery<BillHitFlat>($"""
                SELECT family_key AS "FamilyKey", title AS "Title", numbers AS "Numbers", last_date AS "LastDate", debates AS "Debates",
                       speeches AS "Speeches"
                FROM bill_pages
                WHERE numbers @> ARRAY[{query.Number}::text] OR family_key = {query.FamilyKey} OR {query.Text} <% title
                   OR title ILIKE '%' || {query.Text} || '%'
                ORDER BY (numbers @> ARRAY[{query.Number}::text]) DESC, (family_key = {query.FamilyKey}) DESC,
                         word_similarity({query.Text}, title) DESC, last_date DESC
                LIMIT {limit}
                """).ToListAsync(cancellationToken);
        return [.. hits.Select(h => new BillSearchHit(h.FamilyKey, h.Title, h.Numbers, h.LastDate, h.Debates, h.Speeches))];
    }

    /// <summary>
    /// The families whose speeches the pages show a valid analysis of the model for, the most analysed first: the
    /// showcase of the home page. Votes are counted on the stored page, so the number is the one the page shows.
    /// </summary>
    public async Task<IReadOnlyList<AnalysedBill>> GetAnalysedBillsAsync(int limit, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Database.SqlQuery<AnalysedBill>($"""
            WITH analysed AS (
                SELECT d.family_key, count(*)::int AS speeches
                FROM speech_analysis_pages a
                JOIN speeches s USING (speech_id)
                JOIN debates d USING (question_id, debate_date)
                WHERE a.payload->>'status' = 'ok'
                GROUP BY d.family_key
            )
            SELECT b.family_key AS "FamilyKey", b.title AS "Title", b.last_date AS "LastDate", b.debates AS "Debates", b.speeches AS "Speeches",
                   (SELECT coalesce(sum(json_array_length(st->'votes')), 0)::int FROM json_array_elements(b.payload->'stages') st) AS "Votes",
                   a.speeches AS "AnalysedSpeeches"
            FROM analysed a JOIN bill_pages b USING (family_key)
            ORDER BY a.speeches DESC, b.last_date DESC, b.family_key
            LIMIT {limit}
            """).ToListAsync(cancellationToken);
    }

    /// <summary>The page of a deputy; the older roll-call id of a deputy who changed surname finds it too.</summary>
    public async Task<StoredPage?> GetDeputyPageAsync(int radaId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.DeputyPages
            .Where(d => d.RadaIds.Contains(radaId))
            .Select(d => new StoredPage(d.RadaId.ToString(CultureInfo.InvariantCulture), d.BuiltAt, d.Payload))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Deputies by any name they carried; an empty query lists all of them by name.</summary>
    public async Task<IReadOnlyList<DeputySearchHit>> SearchDeputiesAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var query = text.Trim();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var factions = await FactionsAsync(db, cancellationToken);
        var hits = await db.Database.SqlQuery<DeputyHitFlat>($"""
            SELECT rada_id AS "RadaId", full_name AS "FullName", names AS "Names", speeches AS "Speeches",
                   (payload->'faction_history'->-1->>'faction_code')::int AS "FactionCode"
            FROM deputy_pages
            WHERE {query} = '' OR {query} <% names OR names ILIKE '%' || {query} || '%'
            ORDER BY CASE WHEN {query} = '' THEN 0 ELSE word_similarity({query}, names) END DESC, full_name
            LIMIT {limit}
            """).ToListAsync(cancellationToken);
        return [.. hits.Select(h => new DeputySearchHit(h.RadaId, h.FullName, h.Names, h.Speeches, h.FactionCode,
            h.FactionCode is { } c && factions.TryGetValue(c, out var f) ? FactionNames.ShortName(f.Name) : null))];
    }

    /// <summary>
    /// One page of a deputy's votes (not registrations), newest first, each compared with the
    /// majority of the deputy's faction at the time (<see cref="FactionMajority"/>).
    /// </summary>
    public async Task<DeputyVoteList?> GetDeputyVotesAsync(int radaId, VoteFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var owner = await db.DeputyPages
            .Where(d => d.RadaIds.Contains(radaId))
            .Select(d => new OwnerFlat(d.RadaId, d.RadaIds))
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return null;
        }

        var (pageId, radaIds) = (owner.RadaId, owner.RadaIds);

        // Vote ids grow with time (no exception in the data), so "newest first" is the id order and
        // the database can stop after one page. Only deviations need every vote: whether a vote
        // deviates is FactionMajority's rule, applied here and not repeated in SQL.
        int total;
        List<DeputyVoteRow> shown;
        if (filter.DeviationsOnly)
        {
            var deviations = (await ReadDeputyVotesAsync(db, radaIds, filter.KeyOnly, limit: null, offset: 0, cancellationToken))
                .Where(v => v.Verdict == FactionVerdict.AgainstMajority)
                .ToList();
            total = deviations.Count;
            shown = [.. deviations.Skip((page - 1) * pageSize).Take(pageSize)];
        }
        else
        {
            total = (await db.Database.SqlQuery<int>($"""
                SELECT count(*)::int AS "Value" FROM vote_records r JOIN vote_events v USING (vote_event_id)
                WHERE r.rada_id = ANY({radaIds}) AND v.kind IS DISTINCT FROM 'registration' AND ({filter.KeyOnly} = false OR v.polarity <> 0)
                """).ToListAsync(cancellationToken))[0];
            shown = await ReadDeputyVotesAsync(db, radaIds, filter.KeyOnly, pageSize, (page - 1) * pageSize, cancellationToken);
        }

        var shownIds = shown.Select(v => v.VoteEventId).ToArray();
        var details = await (
            from v in db.VoteEvents
            where shownIds.Contains(v.VoteEventId)
            join q in db.AgendaQuestions on v.QuestionId equals q.QuestionId into questions
            from q in questions.DefaultIfEmpty()
            select new
            {
                v.VoteEventId,
                v.At,
                v.Title,
                v.Kind,
                FamilyKey = q == null ? null : q.FamilyKey,
                Number = q == null ? null : q.Number,
                HasPage = db.BillPages.Any(b => q != null && b.FamilyKey == q.FamilyKey),
            }).ToDictionaryAsync(d => d.VoteEventId, cancellationToken);

        var factions = await FactionsAsync(db, cancellationToken);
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
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var speech = (await db.Database.SqlQuery<SpeechFlat>($"""
            SELECT s.speech_id AS "SpeechId", s.debate_date AS "DebateDate", s.question_id AS "QuestionId", q.title AS "QuestionTitle",
                   d.family_key AS "FamilyKey", d.number AS "Number", d.stage AS "Stage", s.speech_type AS "SpeechType",
                   s.amendment_no AS "AmendmentNo", s.words AS "Words", s.person_id AS "PersonId", p.full_name AS "FullName",
                   s.segment_ids AS "SegmentIds", s.utterance_ids AS "UtteranceIds",
                   (SELECT min(u.started_at) FROM utterances u WHERE u.utterance_id = ANY(s.utterance_ids)) AS "At",
                   (SELECT a.payload::text FROM speech_analysis_pages a WHERE a.speech_id = s.speech_id) AS "Analysis"
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN agenda_questions q USING (question_id)
            JOIN persons p USING (person_id)
            WHERE s.speech_id = {speechId}
            """).ToListAsync(cancellationToken)).FirstOrDefault();
        if (speech is null)
        {
            return null;
        }

        var analysis = speech.Analysis is null ? null : JsonSerializer.Deserialize(speech.Analysis, PagesJson.Compact.SpeechAnalysisPage);

        // The paragraphs in the order of the speech (WITH ORDINALITY), each with the directions moved out of it.
        var paragraphs = await db.Database.SqlQuery<ParagraphFlat>($"""
            SELECT g.segment_id AS "SegmentId", g.lang AS "Lang", g.started_at AS "StartedAt", g.text AS "Text",
                   coalesce(array_agg(n.text ORDER BY n.ord) FILTER (WHERE n.text IS NOT NULL), ARRAY[]::text[]) AS "Notes"
            FROM unnest({speech.SegmentIds}::text[]) WITH ORDINALITY AS x(segment_id, i)
            JOIN segments g USING (segment_id)
            LEFT JOIN stage_notes n ON n.segment_id = g.segment_id
            GROUP BY x.i, g.segment_id, g.lang, g.started_at, g.text
            ORDER BY x.i
            """).ToListAsync(cancellationToken);

        var utteranceIds = speech.UtteranceIds;
        var sittings = await (
            from u in db.Utterances
            join s in db.Sittings on u.SittingId equals s.SittingId
            where utteranceIds.Contains(u.UtteranceId)
            select new { s.SittingId, s.SourceUrl })
            .Distinct()
            .OrderBy(s => s.SittingId)
            .ToListAsync(cancellationToken);

        var speaker = await SpeakerAsync(db, speech.PersonId, speech.FullName, speech.DebateDate, speech.At, cancellationToken);
        var factions = await FactionsAsync(db, cancellationToken);
        return new SpeechText(speechId, speech.DebateDate, speech.QuestionId, speech.QuestionTitle, speech.FamilyKey, speech.Number, speech.Stage,
            speech.SpeechType, speech.AmendmentNo > 0 ? speech.AmendmentNo : null, speech.Words, speaker,
            [.. sittings.Select(s => new SittingLink(s.SittingId, s.SourceUrl, Sources.ParlaMint))],
            [.. paragraphs.Select(p => new SpeechParagraph(p.SegmentId, p.Lang, p.StartedAt, p.Text, p.Notes))],
            PageBuilder.FactionList(speaker.FactionCode is { } code ? [code] : [], factions), Sources.ParlaMint, analysis);
    }

    /// <summary>What the pages were built from and what they cover.</summary>
    public async Task<SiteMeta> GetMetaAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var snapshots = (await db.Database.SqlQuery<SnapshotFlat>($"""
            SELECT DISTINCT ON (source) source AS "Source", version AS "Version" FROM source_snapshots ORDER BY source, snapshot_id DESC
            """).ToListAsync(cancellationToken))
            .ToDictionary(s => s.Source, s => s.Version, StringComparer.Ordinal);

        var meta = (await db.Database.SqlQuery<MetaFlat>($"""
            SELECT (SELECT pipeline_version FROM bill_pages ORDER BY built_at DESC LIMIT 1) AS "PipelineVersion",
                   (SELECT max(built_at) FROM bill_pages) AS "BuiltAt",
                   (SELECT count(*) FROM bill_pages)::int AS "BillPages", (SELECT count(*) FROM deputy_pages)::int AS "DeputyPages",
                   (SELECT min(debate_date) FROM speeches) AS "FirstSpeech", (SELECT max(debate_date) FROM speeches) AS "LastSpeech",
                   (SELECT min(at)::date FROM vote_events) AS "FirstVote", (SELECT max(at)::date FROM vote_events) AS "LastVote"
            """).ToListAsync(cancellationToken))[0];
        return new SiteMeta(meta.PipelineVersion, meta.BuiltAt, snapshots, meta.BillPages, meta.DeputyPages,
            meta.FirstSpeech, meta.LastSpeech, meta.FirstVote, meta.LastVote, "docs/en/reports/data-quality.md");
    }

    private sealed record DeputyVoteRow(int VoteEventId, int? Polarity, int Choice, int? FactionCode, FactionVoteCounts? Faction, FactionVerdict Verdict);

    /// <summary>
    /// A deputy's votes, newest first, with the faction at the time and how it voted. The ids come as
    /// a parameter, not joined from deputy_pages: the planner then estimates the row count right, and
    /// the covering index (vote_records_deputy_choice_idx) keeps it an index-only scan.
    /// </summary>
    private static async Task<List<DeputyVoteRow>> ReadDeputyVotesAsync(
        RadaDbContext db, int[] radaIds, bool keyOnly, int? limit, int offset, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<DeputyVoteFlat>($"""
            SELECT r.vote_event_id AS "VoteEventId", v.polarity AS "Polarity", r.choice AS "Choice", m.faction_code AS "FactionCode",
                   t.votes_for AS "VotesFor", t.votes_against AS "VotesAgainst", t.abstain AS "Abstain", t.not_voting AS "NotVoting",
                   t.absent AS "Absent"
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            LEFT JOIN vote_faction_tallies t ON t.vote_event_id = r.vote_event_id AND t.faction_code = m.faction_code
            WHERE r.rada_id = ANY({radaIds}) AND v.kind IS DISTINCT FROM 'registration' AND ({keyOnly} = false OR v.polarity <> 0)
            ORDER BY r.vote_event_id DESC
            LIMIT {limit}::int OFFSET {offset}
            """).ToListAsync(cancellationToken);

        return [.. rows.Select(r =>
        {
            var faction = r.VotesFor is null
                ? null
                : new FactionVoteCounts(r.VotesFor.Value, r.VotesAgainst!.Value, r.Abstain!.Value, r.NotVoting!.Value, r.Absent!.Value);
            var verdict = r.FactionCode is { } c && faction is not null ? FactionMajority.Compare(r.Choice, c, faction) : FactionVerdict.NotCounted;
            return new DeputyVoteRow(r.VoteEventId, r.Polarity, r.Choice, r.FactionCode, faction, verdict);
        })];
    }

    private static async Task<SpeakerRef> SpeakerAsync(RadaDbContext db, string personId, string name, DateOnly date, DateTime? at, CancellationToken cancellationToken)
    {
        var linked = await (
            from l in db.PersonLinks
            join d in db.Deputies on l.RadaId equals d.RadaId
            where l.PersonId == personId
            select new { l.RadaId, l.Method, d.DateBegin, d.DateEnd })
            .ToListAsync(cancellationToken);
        var links = linked.Select(l => new PersonLinkRow(personId, l.RadaId, l.Method)).ToList();
        var mandates = linked.Select(l => new Mandate(l.RadaId, l.DateBegin, l.DateEnd)).ToList();

        var radaIds = links.Select(l => l.RadaId).ToArray();
        var memberships = new List<FactionMembership>();
        int? deputyPage = null;
        if (radaIds.Length > 0)
        {
            memberships = await db.FactionMemberships
                .Where(m => radaIds.Contains(m.RadaId))
                .Select(m => new FactionMembership(m.RadaId, m.FactionCode, m.FromAt, m.ToAt))
                .ToListAsync(cancellationToken);
            deputyPage = await db.DeputyPages
                .Where(d => d.RadaIds.Any(id => radaIds.Contains(id)))
                .Select(d => (int?)d.RadaId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return PageBuilder.Speaker(personId, name, links, deputyPage, new FactionTimeline(memberships, mandates), date, at);
    }

    private static async Task<Dictionary<int, Faction>> FactionsAsync(RadaDbContext db, CancellationToken cancellationToken) =>
        (await db.RadaFactions.Select(f => new { f.Code, f.Name, f.Kind }).ToListAsync(cancellationToken))
            .ToDictionary(f => (int)f.Code, f => new Faction(f.Code, f.Name, Enum.Parse<FactionKind>(f.Kind, ignoreCase: true)));

    private static string Verdict(FactionVerdict verdict) => verdict switch
    {
        FactionVerdict.WithMajority => "with",
        FactionVerdict.AgainstMajority => "against",
        _ => "not_counted",
    };
}
