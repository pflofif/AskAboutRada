using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rada.Core.Alignment;

namespace Rada.Data.Alignment;

public sealed record DayUtterance(AlignUtterance Utterance, string? PersonId, string Role);

public sealed record ChronologyRow(int Ord, DateTime At, string Kind, string? ShortKey, long QuestionId, int? VoteEventId, int? VotesFor);

public sealed record TallyRow(string SegmentId, string Text, DateTime? StartedAt);

/// <summary>Reads one sitting day for <see cref="TranscriptAligner"/> and <see cref="VoteAnchors"/>, writes their results.</summary>
public sealed class AlignStore(IDbContextFactory<RadaDbContext> contexts)
{
    /// <summary>A paragraph that starts like a vote result ("За-275"); PostgreSQL's <c>~</c>.</summary>
    private const string TallyPattern = @"^\s*За\s*[-–—]\s*[0-9]+";

    public async Task<IReadOnlyList<DateOnly>> ReadSittingDatesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Sittings.Select(s => s.SittingDate).Distinct().OrderBy(d => d).ToListAsync(cancellationToken);
    }

    /// <summary>The day's utterances in transcript order, each with the speaker's name keys valid on that day.</summary>
    public async Task<IReadOnlyList<DayUtterance>> ReadUtterancesAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var utterances = await (
            from u in db.Utterances
            join s in db.Sittings on u.SittingId equals s.SittingId
            where s.SittingDate == date
            orderby s.MeetingNo, u.Ord
            select new
            {
                u.UtteranceId,
                u.PersonId,
                u.Role,
                u.StartedAt,
                Keys = db.PersonNames
                    .Where(n => n.PersonId == u.PersonId
                        && (n.FromDate == null || n.FromDate <= s.SittingDate)
                        && (n.ToDate == null || n.ToDate >= s.SittingDate))
                    .Select(n => n.ShortKey)
                    .ToList(),
            }).ToListAsync(cancellationToken);

        return [.. utterances.Select(u => new DayUtterance(
            new AlignUtterance(u.UtteranceId, u.StartedAt, u.Keys.ToHashSet(StringComparer.Ordinal)), u.PersonId, u.Role))];
    }

    public async Task<IReadOnlyList<ChronologyRow>> ReadChronologyAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (
            from c in db.ChronEvents
            where c.EventDate == date
            join v in db.VoteEvents on c.VoteEventId equals (int?)v.VoteEventId into votes
            from v in votes.DefaultIfEmpty()
            orderby c.Ord
            select new ChronologyRow(c.Ord, c.At, c.Kind, c.ShortKey, c.QuestionId, c.VoteEventId, v == null ? null : v.VotesFor))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Paragraphs that start like a vote result ("За-275"), in transcript order.</summary>
    public async Task<IReadOnlyList<TallyRow>> ReadTallyCandidatesAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await (
            from g in db.Segments
            join u in db.Utterances on g.UtteranceId equals u.UtteranceId
            join s in db.Sittings on u.SittingId equals s.SittingId
            where s.SittingDate == date && Regex.IsMatch(g.Text, TallyPattern)
            orderby s.MeetingNo, u.Ord, g.Ord
            select new TallyRow(g.SegmentId, g.Text, g.StartedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The day's question of every utterance and the paragraph of every vote, through staging tables: one statement for
    /// the day instead of one per row.
    /// </summary>
    public async Task WriteDayAsync(
        DateOnly date,
        IReadOnlyList<UtteranceAssignment> assignments,
        IReadOnlyList<VoteAnchor> anchors,
        CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = db.Connection();

        await db.Database.ExecuteSqlRawAsync(
            "CREATE TEMP TABLE staging_assignments (utterance_id text, question_id bigint, align_method text) ON COMMIT DROP", cancellationToken);
        await Sql.CopyAsync(connection, "staging_assignments", ["utterance_id", "question_id", "align_method"],
            assignments, a => [a.UtteranceId, a.QuestionId, a.Method.ToString().ToLowerInvariant()], cancellationToken);
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE utterances u SET question_id = a.question_id, align_method = a.align_method
            FROM staging_assignments a WHERE u.utterance_id = a.utterance_id
            """, cancellationToken);

        await db.VoteEvents
            .Where(v => db.ChronEvents.Any(c => c.EventDate == date && c.VoteEventId == v.VoteEventId))
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.AnchorSegmentId, (string?)null), cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TEMP TABLE staging_anchors (vote_event_id integer, segment_id text) ON COMMIT DROP", cancellationToken);
        await Sql.CopyAsync(connection, "staging_anchors", ["vote_event_id", "segment_id"],
            anchors, a => [a.VoteEventId, a.SegmentId], cancellationToken);
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE vote_events v SET anchor_segment_id = a.segment_id
            FROM staging_anchors a WHERE v.vote_event_id = a.vote_event_id
            """, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
