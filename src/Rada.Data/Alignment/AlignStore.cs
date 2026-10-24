using Npgsql;
using Rada.Core.Alignment;

namespace Rada.Data.Alignment;

public sealed record DayUtterance(AlignUtterance Utterance, string? PersonId, string Role);

public sealed record ChronologyRow(int Ord, DateTime At, string Kind, string? ShortKey, long QuestionId, int? VoteEventId, int? VotesFor);

public sealed record TallyRow(string SegmentId, string Text, DateTime? StartedAt);

/// <summary>Reads one sitting day for <see cref="TranscriptAligner"/> and <see cref="VoteAnchors"/>, writes their results.</summary>
public sealed class AlignStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<DateOnly>> ReadSittingDatesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var dates = await Sql.ReadSetAsync<DateOnly>(connection, "SELECT DISTINCT sitting_date FROM sittings", cancellationToken);
        return [.. dates.Order()];
    }

    /// <summary>The day's utterances in transcript order, each with the speaker's name keys valid on that day.</summary>
    public async Task<IReadOnlyList<DayUtterance>> ReadUtterancesAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT u.utterance_id, u.person_id, u.role, u.started_at,
                   coalesce(array_agg(n.short_key) FILTER (WHERE n.short_key IS NOT NULL), '{}')
            FROM utterances u
            JOIN sittings s USING (sitting_id)
            LEFT JOIN person_names n ON n.person_id = u.person_id
                 AND (n.from_date IS NULL OR n.from_date <= s.sitting_date)
                 AND (n.to_date IS NULL OR n.to_date >= s.sitting_date)
            WHERE s.sitting_date = $1
            GROUP BY u.utterance_id, u.person_id, u.role, u.started_at, s.meeting_no, u.ord
            ORDER BY s.meeting_no, u.ord
            """, date);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var utterances = new List<DayUtterance>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var startedAt = reader.IsDBNull(3) ? (DateTime?)null : reader.GetDateTime(3);
            var keys = reader.GetFieldValue<string[]>(4).ToHashSet(StringComparer.Ordinal);
            utterances.Add(new DayUtterance(
                new AlignUtterance(reader.GetString(0), startedAt, keys),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2)));
        }

        return utterances;
    }

    public async Task<IReadOnlyList<ChronologyRow>> ReadChronologyAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT c.ord, c.at, c.kind, c.short_key, c.question_id, c.vote_event_id, v.votes_for
            FROM chron_events c LEFT JOIN vote_events v USING (vote_event_id)
            WHERE c.event_date = $1
            ORDER BY c.ord
            """, date);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<ChronologyRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ChronologyRow(
                reader.GetInt32(0),
                reader.GetDateTime(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6)));
        }

        return rows;
    }

    /// <summary>Paragraphs that start like a vote result ("За-275"), in transcript order.</summary>
    public async Task<IReadOnlyList<TallyRow>> ReadTallyCandidatesAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT g.segment_id, g.text, g.started_at
            FROM segments g
            JOIN utterances u USING (utterance_id)
            JOIN sittings s USING (sitting_id)
            WHERE s.sitting_date = $1 AND g.text ~ '^\s*За\s*[-–—]\s*[0-9]+'
            ORDER BY s.meeting_no, u.ord, g.ord
            """, date);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<TallyRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new TallyRow(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetDateTime(2)));
        }

        return rows;
    }

    public async Task WriteDayAsync(
        DateOnly date,
        IReadOnlyList<UtteranceAssignment> assignments,
        IReadOnlyList<VoteAnchor> anchors,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.ExecuteAsync(connection,
            "CREATE TEMP TABLE staging_assignments (utterance_id text, question_id bigint, align_method text) ON COMMIT DROP", cancellationToken);
        await Sql.CopyAsync(connection, "staging_assignments", ["utterance_id", "question_id", "align_method"],
            assignments, a => [a.UtteranceId, a.QuestionId, a.Method.ToString().ToLowerInvariant()], cancellationToken);
        await Sql.ExecuteAsync(connection, """
            UPDATE utterances u SET question_id = a.question_id, align_method = a.align_method
            FROM staging_assignments a WHERE u.utterance_id = a.utterance_id
            """, cancellationToken);

        await Sql.ExecuteAsync(connection, """
            UPDATE vote_events SET anchor_segment_id = NULL
            WHERE vote_event_id IN (SELECT vote_event_id FROM chron_events WHERE event_date = $1 AND vote_event_id IS NOT NULL)
            """, cancellationToken, date);
        await Sql.ExecuteAsync(connection,
            "CREATE TEMP TABLE staging_anchors (vote_event_id integer, segment_id text) ON COMMIT DROP", cancellationToken);
        await Sql.CopyAsync(connection, "staging_anchors", ["vote_event_id", "segment_id"],
            anchors, a => [a.VoteEventId, a.SegmentId], cancellationToken);
        await Sql.ExecuteAsync(connection, """
            UPDATE vote_events v SET anchor_segment_id = a.segment_id
            FROM staging_anchors a WHERE v.vote_event_id = a.vote_event_id
            """, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
}
