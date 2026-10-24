using Npgsql;
using Rada.Core.Bills;
using Rada.Core.Factions;
using Rada.Core.Names;
using Rada.Core.OpenData;

namespace Rada.Data.Ingest;

/// <summary>Roll-call records of one deputy with one faction code where the official membership says another.</summary>
public sealed record FactionCodeMismatch(int RadaId, string FullName, int RollCallCode, int? OfficialCode, DateOnly First, DateOnly Last, long Records);

/// <summary>Writes Rada open data: deputies, factions, the agenda, bills and chronology days.</summary>
public sealed class OpenDataStore(NpgsqlDataSource dataSource)
{
    private const short Convocation = 9;

    /// <summary>Title of a placeholder for a chronology question missing from the agenda dictionary.</summary>
    public const string MissingQuestionTitle = "(питання відсутнє в довіднику порядку денного)";

    /// <summary>
    /// One row per roll-call id (see <see cref="DeputyRoster"/>). The profile (birthday, photo) is
    /// shared by both ids of a deputy who changed surname.
    /// </summary>
    public async Task WriteDeputiesAsync(IReadOnlyList<DeputyRow> roster, IReadOnlyList<SourceFile> files, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.UpsertAsync(connection, "deputies",
            ["rada_id", "portal_id", "full_name", "short_key", "birth_date", "photo_id", "convocation", "date_begin", "date_end", "profile_url"],
            ["rada_id"],
            roster,
            d => [d.RadaId, d.Profile?.PortalId, d.FullName, ShortKeyOf(d.FullName), d.Profile?.BirthDate, d.Profile?.PhotoId,
                  Convocation, d.Profile?.DateBegin, d.Profile?.DateEnd, d.Profile?.ProfileUrl],
            cancellationToken);

        await IngestedFiles.MarkAsync(connection, files, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task WriteFactionsAsync(IReadOnlyList<Faction> factions, IReadOnlyList<SourceFile> files, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.UpsertAsync(connection, "rada_factions", ["code", "name", "kind"], ["code"],
            factions, f => [(short)f.Code, f.Name, f.Kind.ToString().ToLowerInvariant()], cancellationToken);
        await IngestedFiles.MarkAsync(connection, files, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Replaces every membership: the source file is the complete history of the convocation.</summary>
    public async Task WriteFactionMembershipsAsync(IReadOnlyList<FactionMembership> memberships, IReadOnlyList<SourceFile> files, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.ExecuteAsync(connection, "DELETE FROM faction_memberships", cancellationToken);
        await Sql.CopyAsync(connection, "faction_memberships", ["rada_id", "from_at", "to_at", "faction_code"],
            memberships, m => [m.RadaId, m.From, m.To, (short)m.FactionCode], cancellationToken);
        await IngestedFiles.MarkAsync(connection, files, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Roll-call records whose faction code differs from the official membership at the time of the
    /// vote, grouped by deputy and pair of factions. <see cref="FactionCodeMismatch.OfficialCode"/> is
    /// <c>null</c> when no membership covers the vote.
    /// </summary>
    public async Task<IReadOnlyList<FactionCodeMismatch>> ReadFactionCodeMismatchesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, """
            SELECT r.rada_id, d.full_name, r.faction_code, m.faction_code, min(v.at)::date, max(v.at)::date, count(*)
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            JOIN deputies d USING (rada_id)
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            WHERE m.faction_code IS DISTINCT FROM r.faction_code
            GROUP BY 1, 2, 3, 4
            ORDER BY 2, 5
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var mismatches = new List<FactionCodeMismatch>();
        while (await reader.ReadAsync(cancellationToken))
        {
            mismatches.Add(new FactionCodeMismatch(
                reader.GetInt32(0), reader.GetString(1), reader.GetInt16(2), reader.IsDBNull(3) ? null : reader.GetInt16(3),
                reader.GetFieldValue<DateOnly>(4), reader.GetFieldValue<DateOnly>(5), reader.GetInt64(6)));
        }

        return mismatches;
    }

    /// <summary>Questions are upserted (utterances point at them); reporters are replaced.</summary>
    public async Task WriteAgendaAsync(IReadOnlyList<AgendaQuestion> questions, IReadOnlyList<SourceFile> files, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.UpsertAsync(connection, "agenda_questions",
            ["question_id", "agenda_date", "number", "init_kind", "title", "family_key"],
            ["question_id"],
            questions,
            q => [q.QuestionId, q.AgendaDate, q.Number, q.InitKind, q.Title, BillNumber.Parse(q.Number)?.FamilyKey],
            cancellationToken);

        await Sql.ExecuteAsync(connection, "DELETE FROM question_reporters", cancellationToken);
        await Sql.CopyAsync(connection, "question_reporters",
            ["question_id", "ord", "kind", "position", "name"],
            questions.SelectMany(q => q.Reporters.Select((r, i) => (q.QuestionId, Ord: (short)(i + 1), Reporter: r))),
            x => [x.QuestionId, x.Ord, x.Reporter.Kind.ToString(), x.Reporter.Position, x.Reporter.Name],
            cancellationToken);

        await IngestedFiles.MarkAsync(connection, files, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Bills are upserted; their passage is replaced. Passings of unknown bills are dropped and counted.</summary>
    public async Task<int> WriteBillsAsync(
        IReadOnlyList<Bill> bills,
        IReadOnlyList<BillPassing> passings,
        IReadOnlyList<SourceFile> files,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.UpsertAsync(connection, "bills",
            ["bill_id", "number", "family_key", "role", "type", "title", "registered_at", "initiator", "rubric", "current_phase", "current_phase_date", "source_url"],
            ["bill_id"],
            bills,
            b =>
            {
                var number = BillNumber.Parse(b.Number);
                return [b.BillId, b.Number, number?.FamilyKey ?? b.Number, number?.Role.ToString().ToLowerInvariant(), b.Type, b.Title,
                        b.RegisteredAt, b.Initiator, b.Rubric, b.CurrentPhase, b.CurrentPhaseDate, b.Url];
            },
            cancellationToken);

        var billIds = bills.Select(b => b.BillId).ToHashSet();
        var known = passings.Where(p => billIds.Contains(p.BillId)).ToList();
        await Sql.ExecuteAsync(connection, "DELETE FROM bill_passings", cancellationToken);
        await Sql.CopyAsync(connection, "bill_passings",
            ["bill_id", "ord", "passed_on", "title"],
            known.GroupBy(p => p.BillId).SelectMany(g => g.OrderBy(p => p.PassedOn).Select((p, i) => (Passing: p, Ord: (short)(i + 1)))),
            x => [x.Passing.BillId, x.Ord, x.Passing.PassedOn, x.Passing.Title],
            cancellationToken);

        await IngestedFiles.MarkAsync(connection, files, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return passings.Count - known.Count;
    }

    public async Task<HashSet<int>> ReadRadaIdsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await Sql.ReadSetAsync<int>(connection, "SELECT rada_id FROM deputies", cancellationToken);
    }

    /// <summary>
    /// Replaces one chronology day: its events, the votes they carry and every roll-call record.
    /// Vote events keep the columns later stages compute (kind, polarity, stage, anchor).
    /// </summary>
    public async Task WriteChronologyDayAsync(ChronDay day, SourceFile file, CancellationToken cancellationToken)
    {
        var events = day.Questions.SelectMany(q => q.Events.Select(e => (q.QuestionId, Event: e))).ToList();
        var votes = events
            .Where(x => x.Event.Result is not null)
            .DistinctBy(x => x.Event.Result!.VoteEventId)
            .ToList();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await Sql.ExecuteAsync(connection, """
            DELETE FROM vote_records WHERE vote_event_id IN
                (SELECT vote_event_id FROM chron_events WHERE event_date = $1 AND vote_event_id IS NOT NULL)
            """, cancellationToken, day.Date);
        await Sql.ExecuteAsync(connection, "DELETE FROM chron_events WHERE event_date = $1", cancellationToken, day.Date);

        await Sql.UpsertAsync(connection, "vote_events",
            ["vote_event_id", "question_id", "at", "title", "votes_for", "votes_against", "abstain", "not_voting", "absent", "presence", "total", "adopted"],
            ["vote_event_id"],
            votes,
            x =>
            {
                var r = x.Event.Result!;
                return [r.VoteEventId, x.QuestionId, x.Event.At, x.Event.Name, r.For, r.Against, r.Abstain, r.NotVoting, r.Absent, r.Presence, r.Total, r.Adopted];
            },
            cancellationToken);

        // Registrations are attendance checks, not votes; they are known to be so from the source.
        await Sql.ExecuteAsync(connection, """
            UPDATE vote_events SET kind = 'registration', polarity = 0 WHERE vote_event_id = ANY($1)
            """, cancellationToken,
            votes.Where(x => x.Event.Kind == ChronEventKind.Registration).Select(x => x.Event.Result!.VoteEventId).ToArray());

        // 16 chronology questions are missing from the agenda dictionary; placeholders keep utterances' foreign key.
        await Sql.ExecuteAsync(connection, """
            INSERT INTO agenda_questions (question_id, agenda_date, title)
            SELECT DISTINCT unnest($2::bigint[]), $1, $3
            ON CONFLICT (question_id) DO NOTHING
            """, cancellationToken, day.Date, day.Questions.Select(q => q.QuestionId).Distinct().ToArray(), MissingQuestionTitle);

        await Sql.CopyAsync(connection, "chron_events",
            ["event_date", "ord", "question_id", "at", "kind", "name", "short_key", "vote_event_id"],
            events,
            x => [day.Date, x.Event.Ord, x.QuestionId, x.Event.At, KindName(x.Event.Kind), x.Event.Name,
                  x.Event.Kind == ChronEventKind.Speech ? ShortNameKey.FromShortName(x.Event.Name) : null, x.Event.Result?.VoteEventId],
            cancellationToken);

        await Sql.CopyAsync(connection, "vote_records",
            ["vote_event_id", "rada_id", "faction_code", "choice"],
            votes.SelectMany(x => x.Event.Result!.Records.DistinctBy(r => r.RadaId).Select(r => (x.Event.Result!.VoteEventId, Record: r))),
            x => [x.VoteEventId, x.Record.RadaId, (short)x.Record.FactionCode, (short)x.Record.Choice],
            cancellationToken);

        await IngestedFiles.MarkAsync(connection, [file], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Adds placeholder deputies for roll-call ids that no dictionary lists, so the roll-call records
    /// keep their foreign key. Returns how many were added.
    /// </summary>
    public async Task<int> AddUnknownDeputiesAsync(IReadOnlyCollection<int> radaIds, CancellationToken cancellationToken)
    {
        if (radaIds.Count == 0)
        {
            return 0;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await Sql.UpsertAsync(connection, "deputies", ["rada_id", "full_name", "short_key", "convocation"], ["rada_id"],
            radaIds, id => [id, $"id_mp {id}", "", Convocation], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return radaIds.Count;
    }

    private static string KindName(ChronEventKind kind) => kind switch
    {
        ChronEventKind.OpenVote => "open_vote",
        _ => kind.ToString().ToLowerInvariant(),
    };

    /// <summary>"Пашковський Максим Ігорович" → ShortNameKey of surname, forename, patronymic.</summary>
    private static string ShortKeyOf(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? ShortNameKey.FromParts(parts[0], parts[1], parts.ElementAtOrDefault(2)) : ShortNameKey.NormalizeWord(fullName);
    }
}
