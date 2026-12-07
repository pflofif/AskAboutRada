using Microsoft.EntityFrameworkCore;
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

public sealed class DebatesStore(IDbContextFactory<RadaDbContext> contexts)
{
    /// <summary>Days with aligned transcripts or with chronology: votes are classified even where no transcript exists.</summary>
    public async Task<IReadOnlyList<DateOnly>> ReadDatesAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var aligned =
            from s in db.Sittings
            join u in db.Utterances on s.SittingId equals u.SittingId
            where u.QuestionId != null
            select s.SittingDate;
        var dates = await aligned.Union(db.ChronEvents.Select(c => c.EventDate)).ToListAsync(cancellationToken);
        return [.. dates.Order()];
    }

    public async Task<DebateDayInput> ReadDayAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        var paragraphs = await (
            from u in db.Utterances
            join s in db.Sittings on u.SittingId equals s.SittingId
            join g in db.Segments on u.UtteranceId equals g.UtteranceId
            where s.SittingDate == date
            orderby s.MeetingNo, u.Ord, g.Ord
            select new { u.UtteranceId, u.PersonId, u.Role, u.QuestionId, g.SegmentId, g.Text })
            .ToListAsync(cancellationToken);
        var utterances = new List<DayUtteranceText>();
        List<SegmentText>? segments = null;
        foreach (var p in paragraphs)
        {
            if (utterances.Count == 0 || utterances[^1].UtteranceId != p.UtteranceId)
            {
                segments = [];
                utterances.Add(new DayUtteranceText(p.UtteranceId, p.PersonId, p.Role, p.QuestionId, segments));
            }

            segments!.Add(new SegmentText(p.SegmentId, p.Text));
        }

        var votes = await db.VoteEvents
            .Where(v => db.ChronEvents.Any(c => c.EventDate == date && c.Kind == "vote" && c.VoteEventId == v.VoteEventId))
            .OrderBy(v => v.At)
            .Select(v => new DayVote(v.VoteEventId, v.QuestionId, v.Title, v.AnchorSegmentId, v.Adopted))
            .ToListAsync(cancellationToken);

        var questionIds = utterances.Select(u => u.QuestionId).Concat(votes.Select(v => (long?)v.QuestionId)).OfType<long>().Distinct().ToArray();
        var questions = (await db.AgendaQuestions
            .Where(q => questionIds.Contains(q.QuestionId))
            .Select(q => new QuestionInfo(q.QuestionId, q.Number, q.FamilyKey))
            .ToListAsync(cancellationToken))
            .ToDictionary(q => q.QuestionId);

        var families = questions.Values.Select(q => q.FamilyKey).OfType<string>().Distinct().ToArray();
        var reporters = (await (
            from r in db.QuestionReporters
            join q in db.AgendaQuestions on r.QuestionId equals q.QuestionId
            where questionIds.Contains(r.QuestionId) || (q.FamilyKey != null && families.Contains(q.FamilyKey))
            select new { r.QuestionId, q.FamilyKey, q.AgendaDate, r.Kind, r.Name })
            .ToListAsync(cancellationToken))
            .Select(r => new ReporterInfo(r.QuestionId, r.FamilyKey, r.AgendaDate, r.Kind, r.Name))
            .ToList();

        var personIds = utterances.Select(u => u.PersonId).OfType<string>().Distinct().ToArray();
        var names = (await db.PersonNames
            .Where(n => personIds.Contains(n.PersonId))
            .OrderBy(n => n.PersonId).ThenBy(n => n.Ord)
            .Select(n => new { n.PersonId, n.Surname, n.Forename, n.Patronymic })
            .ToListAsync(cancellationToken))
            .GroupBy(n => n.PersonId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)[.. g.Select(n => string.Join(' ', new[] { n.Surname, n.Forename, n.Patronymic }.OfType<string>()))],
                StringComparer.Ordinal);

        var passings = (await (
            from p in db.BillPassings
            join b in db.Bills on p.BillId equals b.BillId
            where p.PassedOn == date
            select new { b.Number, p.Title })
            .ToListAsync(cancellationToken))
            .GroupBy(p => p.Number, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(p => p.Title)], StringComparer.Ordinal);

        return new DebateDayInput(utterances, votes, questions, reporters, names, passings);
    }

    /// <summary>Replaces the day's debates and speeches and records what each vote of the day means.</summary>
    public async Task WriteDayAsync(DateOnly date, DebateDay day, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = db.Connection();

        // Speeches go with their debate (ON DELETE CASCADE).
        await db.Debates.Where(d => d.DebateDate == date).ExecuteDeleteAsync(cancellationToken);
        await Sql.CopyAsync(connection, "debates", ["question_id", "debate_date", "family_key", "number", "stage"],
            day.Debates, d => [d.QuestionId, d.Date, d.FamilyKey, d.Number, d.Stage], cancellationToken);
        await Sql.CopyAsync(connection, "speeches",
            ["speech_id", "question_id", "debate_date", "person_id", "ord", "speech_type", "amendment_no", "utterance_ids", "segment_ids", "words", "text_hash"],
            day.Speeches,
            s => [s.SpeechId, s.QuestionId, s.Date, s.PersonId, s.Ord, s.Type, s.AmendmentNo, s.UtteranceIds.ToArray(), s.SegmentIds.ToArray(), s.Words, s.TextHash],
            cancellationToken);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TABLE staging_meanings (vote_event_id integer, kind text, polarity smallint, stage text,
                                                amendment_no integer, target_number text, rule_id text) ON COMMIT DROP
            """, cancellationToken);
        await Sql.CopyAsync(connection, "staging_meanings",
            ["vote_event_id", "kind", "polarity", "stage", "amendment_no", "target_number", "rule_id"],
            day.Votes,
            v => [v.VoteEventId, SnakeCase(v.Meaning.Kind), (short)v.Meaning.Polarity, StageOf(v.Meaning.Kind),
                  v.Meaning.AmendmentNo, v.TargetNumber, v.Meaning.RuleId],
            cancellationToken);
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE vote_events v SET kind = m.kind, polarity = m.polarity, stage = m.stage,
                   amendment_no = m.amendment_no, target_number = m.target_number, rule_id = m.rule_id
            FROM staging_meanings m WHERE v.vote_event_id = m.vote_event_id
            """, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>BasisAndWhole → basis_and_whole.</summary>
    public static string SnakeCase(VoteKind kind) => DbCodes.Of(kind);

    private static string? StageOf(VoteKind kind) => kind switch
    {
        VoteKind.Basis => "R1",
        VoteKind.BasisAndWhole => "R1W",
        VoteKind.Whole or VoteKind.Amendment => "R2",
        _ => null,
    };
}
