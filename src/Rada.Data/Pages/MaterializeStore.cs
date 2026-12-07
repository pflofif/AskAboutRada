using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Rada.Core.Factions;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;
using Rada.Data.Analysis;

namespace Rada.Data.Pages;

/// <summary>How many pages were written, their total size and the largest one.</summary>
public sealed record PageWriteSummary(int Count, long TotalBytes, string LargestKey, int LargestBytes);

/// <summary>A roll-call record with the deputy's faction at the time of the vote.</summary>
public readonly record struct RecordAtVote(int RadaId, int VoteEventId, int Choice, int? FactionCode);

/// <summary>
/// Reads what the pages are built from, a few set-based queries for all families at once, and
/// writes the pages. The faction at the time of a vote always comes from faction_memberships.
/// Simple reads are LINQ; the set-based ones (FILTER aggregates, LATERAL, joins on a membership's time range, jsonb)
/// stay SQL, mapped by EF Core by column name.
/// </summary>
public sealed class MaterializeStore(IDbContextFactory<RadaDbContext> contexts)
{
    // How each faction voted, by membership at the time of the vote; registrations are not votes.
    private const string TalliesSelect = """
        SELECT r.vote_event_id AS "VoteEventId", m.faction_code AS "FactionCode",
               (count(*) FILTER (WHERE r.choice = 1))::int AS "For", (count(*) FILTER (WHERE r.choice = 2))::int AS "Against",
               (count(*) FILTER (WHERE r.choice = 3))::int AS "Abstain", (count(*) FILTER (WHERE r.choice = 4))::int AS "NotVoting",
               (count(*) FILTER (WHERE r.choice = 0))::int AS "Absent"
        FROM vote_records r
        JOIN vote_events v USING (vote_event_id)
        LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
        WHERE v.kind IS DISTINCT FROM 'registration'
        """;

    // Debates of bill families; @families limits them to some families, NULL means all.
    private const string BillDebates = "d.family_key IS NOT NULL AND (@families IS NULL OR d.family_key = ANY(@families))";

    // Votes taken during a debate: the question's votes on the debate's day.
    private const string DebateVotes = """
        SELECT DISTINCT c.event_date, c.vote_event_id
        FROM chron_events c JOIN vote_events v USING (vote_event_id)
        JOIN debates d ON d.question_id = v.question_id AND d.debate_date = c.event_date
        WHERE c.kind = 'vote' AND
        """ + " " + BillDebates;

    private sealed record TallyFlat(int VoteEventId, short? FactionCode, int For, int Against, int Abstain, int NotVoting, int Absent);

    private sealed record SpeechFlat(
        string SpeechId, long QuestionId, DateOnly Date, string PersonId, string PersonName, int Ord, string SpeechType, int AmendmentNo,
        int Words, string[] SegmentIds, DateTime? At, bool AllDirect, string FirstParagraph);

    private sealed record ArgumentFlat(
        string SpeechId, string Claim, string Polarity, string? SegmentId, string? Quote, int? CharStart, int? CharEnd, string Verification);

    private sealed record StanceFlat(
        string SpeechId, string Label, string Target, string Rationale, short AgreementRuns, short TotalRuns, string[] Evidence, string Model,
        string PromptVersion, DateTimeOffset AnalyzedAt);

    private sealed record InvalidFlat(string SpeechId, string Model, string PromptVersion, DateTimeOffset AnalyzedAt);

    private sealed record SnapshotFlat(string Source, string Version);

    private sealed record RecordFlat(int RadaId, int VoteEventId, short Choice, short? FactionCode);

    /// <summary>Recomputes <c>vote_faction_tallies</c>. Returns the rows written and the records no membership covers.</summary>
    public async Task<(int Rows, long RecordsWithoutMembership)> RefreshTalliesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.VoteFactionTallies.ExecuteDeleteAsync(cancellationToken);
        var rows = await db.Database.ExecuteSqlRawAsync($"""
            INSERT INTO vote_faction_tallies (vote_event_id, faction_code, votes_for, votes_against, abstain, not_voting, absent)
            {TalliesSelect}
            GROUP BY 1, 2
            """, cancellationToken);
        var uncovered = await db.VoteFactionTallies
            .Where(t => t.FactionCode == null)
            .SumAsync(t => (long)t.VotesFor + t.VotesAgainst + t.Abstain + t.NotVoting + t.Absent, cancellationToken);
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
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var familyKeys = families?.ToArray();
        var billDebates = db.Debates.Where(d => d.FamilyKey != null && (familyKeys == null || familyKeys.Contains(d.FamilyKey)));

        var bills = await db.Bills
            .Where(b => billDebates.Any(d => d.FamilyKey == b.FamilyKey))
            .Select(b => new BillRow(b.BillId, b.Number, b.FamilyKey, b.Role, b.Type, b.Title, b.RegisteredAt, b.Initiator, b.Rubric,
                b.CurrentPhase, b.CurrentPhaseDate, b.SourceUrl))
            .ToListAsync(cancellationToken);

        var passings = await (
            from p in db.BillPassings
            join b in db.Bills on p.BillId equals b.BillId
            where billDebates.Any(d => d.FamilyKey == b.FamilyKey)
            select new PassingRow(p.BillId, p.Ord, p.PassedOn, p.Title))
            .ToListAsync(cancellationToken);

        var debates = await (
            from d in billDebates
            join q in db.AgendaQuestions on d.QuestionId equals q.QuestionId
            select new DebateRow(d.QuestionId, d.DebateDate, d.FamilyKey!, d.Number, d.Stage, q.Title))
            .ToListAsync(cancellationToken);

        var sittings = (await (
            from u in db.Utterances
            join s in db.Sittings on u.SittingId equals s.SittingId
            join d in billDebates on new { Question = u.QuestionId, Date = s.SittingDate } equals new { Question = (long?)d.QuestionId, Date = d.DebateDate }
            select new { QuestionId = u.QuestionId!.Value, s.SittingDate, s.SittingId, s.SourceUrl })
            .Distinct()
            .ToListAsync(cancellationToken))
            .Select(s => new SittingRow(s.QuestionId, s.SittingDate, s.SittingId, s.SourceUrl))
            .ToList();

        var votes = await db.Database.SqlQueryRaw<VoteRow>($"""
            SELECT v.vote_event_id AS "VoteEventId", v.question_id AS "QuestionId", dv.event_date AS "Date", v.at AS "At", v.title AS "Title",
                   v.kind AS "Kind", v.polarity AS "Polarity", v.amendment_no AS "AmendmentNo", v.target_number AS "TargetNumber",
                   v.votes_for AS "For", v.votes_against AS "Against", v.abstain AS "Abstain", v.not_voting AS "NotVoting", v.absent AS "Absent",
                   v.adopted AS "Adopted", v.anchor_segment_id AS "AnchorSegmentId", v.rule_id AS "RuleId"
            FROM vote_events v JOIN ({DebateVotes}) dv USING (vote_event_id)
            """, Families(familyKeys)).ToListAsync(cancellationToken);

        var tallies = (familyKeys is null
                ? await db.VoteFactionTallies
                    .Select(t => new TallyFlat(t.VoteEventId, t.FactionCode, t.VotesFor, t.VotesAgainst, t.Abstain, t.NotVoting, t.Absent))
                    .ToListAsync(cancellationToken)
                : await db.Database.SqlQueryRaw<TallyFlat>(
                    $"{TalliesSelect} AND r.vote_event_id IN (SELECT vote_event_id FROM ({DebateVotes}) dv) GROUP BY 1, 2", Families(familyKeys))
                    .ToListAsync(cancellationToken))
            .Select(t => new TallyRow(t.VoteEventId, t.FactionCode, new FactionVoteCounts(t.For, t.Against, t.Abstain, t.NotVoting, t.Absent)))
            .ToList();

        var speeches = (await db.Database.SqlQueryRaw<SpeechFlat>($"""
            SELECT s.speech_id AS "SpeechId", s.question_id AS "QuestionId", s.debate_date AS "Date", s.person_id AS "PersonId",
                   p.full_name AS "PersonName", s.ord AS "Ord", s.speech_type AS "SpeechType", s.amendment_no AS "AmendmentNo", s.words AS "Words",
                   s.segment_ids AS "SegmentIds", u.started_at AS "At", coalesce(u.all_direct, false) AS "AllDirect", g.text AS "FirstParagraph"
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN persons p USING (person_id)
            JOIN segments g ON g.segment_id = s.segment_ids[1]
            CROSS JOIN LATERAL (SELECT min(x.started_at) AS started_at, bool_and(x.align_method = 'direct') AS all_direct
                                FROM utterances x WHERE x.utterance_id = ANY(s.utterance_ids)) u
            WHERE {BillDebates}
            """, Families(familyKeys)).ToListAsync(cancellationToken))
            .Select(s => new SpeechRow(s.SpeechId, s.QuestionId, s.Date, s.PersonId, s.PersonName, s.Ord, s.SpeechType, s.AmendmentNo, s.Words,
                s.SegmentIds, s.At, s.AllDirect, s.FirstParagraph))
            .ToList();

        // The speaker's record in the votes that decide the bill in this debate (polarity + or −),
        // and, for a speech on an amendment, in the vote on that amendment.
        var ownVotes = await db.Database.SqlQueryRaw<OwnVoteRow>($"""
            SELECT DISTINCT s.speech_id AS "SpeechId", r.vote_event_id AS "VoteEventId", r.choice AS "Choice"
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN person_links l ON l.person_id = s.person_id
            JOIN chron_events c ON c.event_date = s.debate_date AND c.kind = 'vote'
            JOIN vote_events v ON v.vote_event_id = c.vote_event_id AND v.question_id = s.question_id
            JOIN vote_records r ON r.vote_event_id = v.vote_event_id AND r.rada_id = l.rada_id
            WHERE {BillDebates}
              AND (v.polarity <> 0 OR (v.kind = 'amendment' AND s.amendment_no > 0 AND v.amendment_no = s.amendment_no))
            """, Families(familyKeys)).ToListAsync(cancellationToken);

        var links = await db.PersonLinks.Select(l => new PersonLinkRow(l.PersonId, l.RadaId, l.Method)).ToListAsync(cancellationToken);
        var deputies = await db.Deputies
            .Select(d => new DeputyInfo(d.RadaId, d.FullName, d.PortalId, d.DateBegin, d.DateEnd, d.ProfileUrl))
            .ToListAsync(cancellationToken);
        var memberships = await db.FactionMemberships
            .Select(m => new FactionMembership(m.RadaId, m.FactionCode, m.FromAt, m.ToAt))
            .ToListAsync(cancellationToken);
        var factions = (await db.RadaFactions.Select(f => new { f.Code, f.Name, f.Kind }).ToListAsync(cancellationToken))
            .Select(f => new Faction(f.Code, f.Name, Enum.Parse<FactionKind>(f.Kind, ignoreCase: true)))
            .ToList();

        var analyses = analysis is null ? [] : await ReadAnalysesAsync(db, familyKeys, analysis, cancellationToken);

        return new PageSources(bills, passings, debates, sittings, votes, tallies, speeches, ownVotes, links, deputies, memberships, factions, analyses, provenance);
    }

    /// <summary>
    /// The stance of each speech under the configuration, with the arguments of its representative run, and the speeches
    /// whose every run was invalid. A stance counts only while the speech text is the one the run read.
    /// </summary>
    private static async Task<List<SpeechAnalysisRow>> ReadAnalysesAsync(
        RadaDbContext db, string[]? familyKeys, AnalysisConfiguration analysis, CancellationToken cancellationToken)
    {
        NpgsqlParameter[] Parameters() =>
        [
            Families(familyKeys),
            new("model", NpgsqlDbType.Text) { Value = analysis.Model },
            new("prompt_hash", NpgsqlDbType.Text) { Value = analysis.PromptHash },
            new("settings_hash", NpgsqlDbType.Text) { Value = analysis.SettingsHash },
        ];
        const string StancesOfConfiguration = $"""
            JOIN analysis_runs r USING (run_id)
            JOIN speeches s ON s.speech_id = st.speech_id AND s.text_hash = r.text_hash
            JOIN debates d USING (question_id, debate_date)
            WHERE {BillDebates} AND st.model = @model AND st.prompt_hash = @prompt_hash AND st.settings_hash = @settings_hash
            """;
        const string Stances = "FROM stances st " + StancesOfConfiguration;
        const string StancesWithArguments = "FROM stances st JOIN arguments a USING (run_id) " + StancesOfConfiguration;

        var arguments = (await db.Database.SqlQueryRaw<ArgumentFlat>($"""
            SELECT st.speech_id AS "SpeechId", a.claim AS "Claim", a.polarity AS "Polarity", a.segment_id AS "SegmentId", a.quote AS "Quote",
                   a.char_start AS "CharStart", a.char_end AS "CharEnd", a.verification AS "Verification"
            {StancesWithArguments}
            ORDER BY st.speech_id, a.ord
            """, Parameters()).ToListAsync(cancellationToken))
            .ToLookup(a => a.SpeechId, a => new AnalysisArgumentRow(a.Claim, a.Polarity, a.SegmentId, a.Quote, a.CharStart, a.CharEnd, a.Verification),
                StringComparer.Ordinal);

        var rows = (await db.Database.SqlQueryRaw<StanceFlat>($"""
            SELECT st.speech_id AS "SpeechId", st.label AS "Label", st.target AS "Target", st.rationale AS "Rationale",
                   st.agreement_runs AS "AgreementRuns", st.total_runs AS "TotalRuns",
                   ARRAY(SELECT jsonb_array_elements_text(r.output->'stance'->'evidence')) AS "Evidence", r.model AS "Model",
                   r.prompt_version AS "PromptVersion", r.created_at AS "AnalyzedAt"
            {Stances}
            """, Parameters()).ToListAsync(cancellationToken))
            .Select(r => new SpeechAnalysisRow(r.SpeechId, "ok", r.Label, r.Target, r.Rationale, r.AgreementRuns, r.TotalRuns, r.Evidence, r.Model,
                r.PromptVersion, r.AnalyzedAt, [.. arguments[r.SpeechId]]))
            .ToList();

        rows.AddRange((await db.Database.SqlQueryRaw<InvalidFlat>($"""
            SELECT DISTINCT ON (s.speech_id) s.speech_id AS "SpeechId", r.model AS "Model", r.prompt_version AS "PromptVersion",
                   r.created_at AS "AnalyzedAt"
            FROM analysis_runs r
            JOIN speeches s ON s.speech_id = r.speech_id AND s.text_hash = r.text_hash
            JOIN debates d USING (question_id, debate_date)
            WHERE {BillDebates} AND r.model = @model AND r.prompt_hash = @prompt_hash AND r.settings_hash = @settings_hash AND r.status = 'invalid'
              AND NOT EXISTS (SELECT 1 FROM stances st
                              WHERE st.speech_id = s.speech_id AND st.model = @model AND st.prompt_hash = @prompt_hash
                                AND st.settings_hash = @settings_hash)
            ORDER BY s.speech_id, r.created_at DESC
            """, Parameters()).ToListAsync(cancellationToken))
            .Select(r => new SpeechAnalysisRow(r.SpeechId, "invalid", null, null, null, 0, 0, [], r.Model, r.PromptVersion, r.AnalyzedAt, [])));
        return rows;
    }

    /// <summary>The latest snapshot version of each source.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ReadSnapshotsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Database.SqlQueryRaw<SnapshotFlat>("""
            SELECT DISTINCT ON (source) source AS "Source", version AS "Version" FROM source_snapshots ORDER BY source, snapshot_id DESC
            """).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Source, r => r.Version, StringComparer.Ordinal);
    }

    /// <summary>Every vote with the bill family of its question, for the deputy pages.</summary>
    public async Task<IReadOnlyList<VoteInfo>> ReadVotesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (
            from v in db.VoteEvents
            join q in db.AgendaQuestions on v.QuestionId equals q.QuestionId into questions
            from q in questions.DefaultIfEmpty()
            select new VoteInfo(v.VoteEventId, v.At, v.Title, v.Kind, v.Polarity, q == null ? null : q.FamilyKey, q == null ? null : q.Number))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Every roll-call record of a vote (not a registration) with the deputy's faction at the time, streamed.</summary>
    public async IAsyncEnumerable<RecordAtVote> ReadRecordsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var records = db.Database.SqlQueryRaw<RecordFlat>("""
            SELECT r.rada_id AS "RadaId", r.vote_event_id AS "VoteEventId", r.choice AS "Choice", m.faction_code AS "FactionCode"
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            WHERE v.kind IS DISTINCT FROM 'registration'
            """).AsAsyncEnumerable();
        await foreach (var r in records.WithCancellation(cancellationToken))
        {
            yield return new RecordAtVote(r.RadaId, r.VoteEventId, r.Choice, r.FactionCode);
        }
    }

    /// <summary>Replaces every bill page in one transaction: readers see the old pages until it commits.</summary>
    public async Task<PageWriteSummary> WriteBillPagesAsync(IEnumerable<BillPageRecord> pages, PageProvenance provenance, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.BillPages.ExecuteDeleteAsync(cancellationToken);
        var sizes = new Sizes();
        await using (var importer = await db.Connection().BeginBinaryImportAsync("""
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
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SpeechAnalysisPages.ExecuteDeleteAsync(cancellationToken);
        var count = 0;
        await using (var importer = await db.Connection().BeginBinaryImportAsync("COPY speech_analysis_pages (speech_id, payload) FROM STDIN (FORMAT BINARY)", cancellationToken))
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
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.DeputyPages.ExecuteDeleteAsync(cancellationToken);
        var sizes = new Sizes();
        await using (var importer = await db.Connection().BeginBinaryImportAsync("""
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
                await importer.WriteAsync(sizes.Add(page.RadaId.ToString(System.Globalization.CultureInfo.InvariantCulture), JsonSerializer.Serialize(page.Page, PagesJson.Compact.DeputyPage)),
                    NpgsqlDbType.Json, cancellationToken);
            }

            await importer.CompleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return sizes.Summary();
    }

    /// <summary>The bill-family filter of the SQL: typed, so a null stays a <c>text[]</c>.</summary>
    private static NpgsqlParameter Families(string[]? familyKeys) =>
        new("families", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = (object?)familyKeys ?? DBNull.Value };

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
}
