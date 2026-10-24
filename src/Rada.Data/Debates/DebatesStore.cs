using System.Text;
using Npgsql;
using Rada.Core.Debates;
using Rada.Core.Votes;

namespace Rada.Data.Debates;

/// <summary>Everything <see cref="DebateBuilder.BuildDay"/> needs for one sitting day.</summary>
public sealed record DebateDayInput(
    IReadOnlyList<DayUtteranceText> Utterances,
    IReadOnlyList<DayVote> Votes,
    IReadOnlyDictionary<long, QuestionInfo> Questions,
    IReadOnlyList<ReporterInfo> Reporters,
    IReadOnlyDictionary<string, IReadOnlyList<string>> PersonNames,
    IReadOnlyDictionary<string, IReadOnlyList<string>> PassingsByNumber);

public sealed class DebatesStore(NpgsqlDataSource dataSource)
{
    /// <summary>Days with aligned transcripts or with chronology: votes are classified even where no transcript exists.</summary>
    public async Task<IReadOnlyList<DateOnly>> ReadDatesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var dates = await Sql.ReadSetAsync<DateOnly>(connection, """
            SELECT DISTINCT s.sitting_date FROM sittings s JOIN utterances u USING (sitting_id) WHERE u.question_id IS NOT NULL
            UNION SELECT DISTINCT event_date FROM chron_events
            """, cancellationToken);
        return [.. dates.Order()];
    }

    public async Task<DebateDayInput> ReadDayAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var utterances = new List<DayUtteranceText>();
        await using (var command = Sql.Command(connection, """
            SELECT u.utterance_id, u.person_id, u.role, u.question_id, g.segment_id, g.text
            FROM utterances u JOIN sittings s USING (sitting_id) JOIN segments g USING (utterance_id)
            WHERE s.sitting_date = $1
            ORDER BY s.meeting_no, u.ord, g.ord
            """, date))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            List<SegmentText>? segments = null;
            while (await reader.ReadAsync(cancellationToken))
            {
                var utteranceId = reader.GetString(0);
                if (utterances.Count == 0 || utterances[^1].UtteranceId != utteranceId)
                {
                    segments = [];
                    utterances.Add(new DayUtteranceText(
                        utteranceId,
                        reader.IsDBNull(1) ? null : reader.GetString(1),
                        reader.GetString(2),
                        reader.IsDBNull(3) ? null : reader.GetInt64(3),
                        segments));
                }

                segments!.Add(new SegmentText(reader.GetString(4), reader.GetString(5)));
            }
        }

        var votes = new List<DayVote>();
        await using (var command = Sql.Command(connection, """
            SELECT v.vote_event_id, v.question_id, v.title, v.anchor_segment_id, v.adopted
            FROM vote_events v
            WHERE v.vote_event_id IN (SELECT vote_event_id FROM chron_events WHERE event_date = $1 AND kind = 'vote')
            ORDER BY v.at
            """, date))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                votes.Add(new DayVote(reader.GetInt32(0), reader.GetInt64(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetBoolean(4)));
            }
        }

        var questionIds = utterances.Select(u => u.QuestionId).Concat(votes.Select(v => (long?)v.QuestionId)).OfType<long>().Distinct().ToArray();
        var questions = new Dictionary<long, QuestionInfo>();
        await using (var command = Sql.Command(connection, "SELECT question_id, number, family_key FROM agenda_questions WHERE question_id = ANY($1)", questionIds))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                questions[reader.GetInt64(0)] = new QuestionInfo(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
            }
        }

        var families = questions.Values.Select(q => q.FamilyKey).OfType<string>().Distinct().ToArray();
        var reporters = new List<ReporterInfo>();
        await using (var command = Sql.Command(connection, """
            SELECT r.question_id, q.family_key, q.agenda_date, r.kind, r.name
            FROM question_reporters r JOIN agenda_questions q USING (question_id)
            WHERE r.question_id = ANY($1) OR q.family_key = ANY($2)
            """, questionIds, families))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                reporters.Add(new ReporterInfo(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.GetFieldValue<DateOnly>(2), reader.GetString(3)[0], reader.GetString(4)));
            }
        }

        var personIds = utterances.Select(u => u.PersonId).OfType<string>().Distinct().ToArray();
        var names = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        await using (var command = Sql.Command(connection, """
            SELECT person_id, array_agg(concat_ws(' ', surname, forename, patronymic) ORDER BY ord)
            FROM person_names WHERE person_id = ANY($1) GROUP BY person_id
            """, (object)personIds))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                names[reader.GetString(0)] = reader.GetFieldValue<string[]>(1);
            }
        }

        var passings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await using (var command = Sql.Command(connection, """
            SELECT b.number, p.title FROM bill_passings p JOIN bills b USING (bill_id) WHERE p.passed_on = $1
            """, date))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var number = reader.GetString(0);
                if (!passings.TryGetValue(number, out var titles))
                {
                    passings[number] = titles = [];
                }

                titles.Add(reader.GetString(1));
            }
        }

        return new DebateDayInput(utterances, votes, questions, reporters, names,
            passings.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal));
    }

    /// <summary>Replaces the day's debates and speeches and records what each vote of the day means.</summary>
    public async Task WriteDayAsync(DateOnly date, DebateDay day, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.ExecuteAsync(connection, "DELETE FROM debates WHERE debate_date = $1", cancellationToken, date);
        await Sql.CopyAsync(connection, "debates", ["question_id", "debate_date", "family_key", "number", "stage"],
            day.Debates, d => [d.QuestionId, d.Date, d.FamilyKey, d.Number, d.Stage], cancellationToken);
        await Sql.CopyAsync(connection, "speeches",
            ["speech_id", "question_id", "debate_date", "person_id", "ord", "speech_type", "amendment_no", "utterance_ids", "segment_ids", "words", "text_hash"],
            day.Speeches,
            s => [s.SpeechId, s.QuestionId, s.Date, s.PersonId, s.Ord, s.Type, s.AmendmentNo, s.UtteranceIds.ToArray(), s.SegmentIds.ToArray(), s.Words, s.TextHash],
            cancellationToken);

        await Sql.ExecuteAsync(connection, """
            CREATE TEMP TABLE staging_meanings (vote_event_id integer, kind text, polarity smallint, stage text,
                                                amendment_no integer, target_number text, rule_id text) ON COMMIT DROP
            """, cancellationToken);
        await Sql.CopyAsync(connection, "staging_meanings",
            ["vote_event_id", "kind", "polarity", "stage", "amendment_no", "target_number", "rule_id"],
            day.Votes,
            v => [v.VoteEventId, SnakeCase(v.Meaning.Kind), (short)v.Meaning.Polarity, StageOf(v.Meaning.Kind),
                  v.Meaning.AmendmentNo, v.TargetNumber, v.Meaning.RuleId],
            cancellationToken);
        await Sql.ExecuteAsync(connection, """
            UPDATE vote_events v SET kind = m.kind, polarity = m.polarity, stage = m.stage,
                   amendment_no = m.amendment_no, target_number = m.target_number, rule_id = m.rule_id
            FROM staging_meanings m WHERE v.vote_event_id = m.vote_event_id
            """, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>BasisAndWhole → basis_and_whole.</summary>
    public static string SnakeCase(VoteKind kind)
    {
        var name = kind.ToString();
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(name[i]));
        }

        return builder.ToString();
    }

    private static string? StageOf(VoteKind kind) => kind switch
    {
        VoteKind.Basis => "R1",
        VoteKind.BasisAndWhole => "R1W",
        VoteKind.Whole or VoteKind.Amendment => "R2",
        _ => null,
    };
}
