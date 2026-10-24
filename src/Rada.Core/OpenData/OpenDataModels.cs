namespace Rada.Core.OpenData;

/// <summary>An id used in roll-call results (<c>id_mp</c>). Deputies who changed their surname have two.</summary>
public sealed record VoteIdentity(int RadaId, string FullName);

/// <summary>A deputy's profile from <c>mps09-data</c>; <see cref="RadaIds"/> lists every roll-call id of the person.</summary>
/// <param name="ProfileUrl">The deputy's page on the Rada site (<c>anketa_url</c>).</param>
public sealed record DeputyProfile(
    int PortalId,
    IReadOnlyList<int> RadaIds,
    string LastName,
    string FirstName,
    string? Patronymic,
    string FullName,
    DateOnly? BirthDate,
    string? PhotoId,
    DateOnly? DateBegin,
    DateOnly? DateEnd,
    string? ProfileUrl = null);

public enum FactionKind
{
    None,
    Faction,
    Group,
}

public sealed record Faction(int Code, string Name, FactionKind Kind);

/// <summary>One row of <c>mps-trans_fr.csv</c>: a deputy, named in full, in a faction, a group or "Позафракційні" between two moments.</summary>
/// <param name="From">Kyiv local time, inclusive.</param>
/// <param name="To">Exclusive; <c>null</c> while the membership lasts.</param>
public sealed record FactionTransition(int Convocation, string FullName, string FactionName, DateTime From, DateTime? To);

public sealed record Reporter(char Kind, string? Position, string Name);

/// <param name="Number">Registration number such as <c>5599-П3</c>; <c>null</c> for items that are not bills.</param>
/// <param name="InitKind">Д (deputy), П (President), У (Cabinet), Б (National Bank); <c>null</c> when none.</param>
public sealed record AgendaQuestion(
    long QuestionId,
    DateOnly AgendaDate,
    string? Number,
    string? InitKind,
    string Title,
    IReadOnlyList<Reporter> Reporters);

public enum ChronEventKind
{
    Speech,
    Vote,
    Registration,
    /// <summary>"Відкрите голосування": a vote without roll-call results.</summary>
    OpenVote,
    Other,
}

public sealed record VoteRecord(int RadaId, int FactionCode, int Choice);

public sealed record VoteResult(
    int VoteEventId,
    int? For,
    int? Against,
    int? Abstain,
    int? NotVoting,
    int? Absent,
    int? Presence,
    int? Total,
    bool? Adopted,
    IReadOnlyList<VoteRecord> Records);

/// <param name="Ord">Position in the day; runs across all question visits.</param>
/// <param name="At">Kyiv local time.</param>
/// <param name="Name">Speaker as "Разумков Д.О." for speeches, the vote title for votes.</param>
public sealed record ChronEvent(int Ord, DateTime At, ChronEventKind Kind, string Name, VoteResult? Result);

/// <summary>One visit of a question in a day; the same question can be visited several times.</summary>
public sealed record ChronQuestion(long QuestionId, DateTime? StartedAt, IReadOnlyList<ChronEvent> Events);

public sealed record ChronDay(DateOnly Date, IReadOnlyList<ChronQuestion> Questions);

/// <param name="Url">The bill's card on the Rada site, as the register gives it.</param>
public sealed record Bill(
    int BillId,
    string Number,
    string Type,
    string Title,
    DateOnly? RegisteredAt,
    string? Initiator,
    string? Rubric,
    string? CurrentPhase,
    DateOnly? CurrentPhaseDate,
    string? Url = null);

public sealed record BillPassing(int BillId, DateOnly PassedOn, string Title);

/// <summary>Roll-call choice codes from the portal's readme.</summary>
public static class VoteChoice
{
    public const int Absent = 0;
    public const int For = 1;
    public const int Against = 2;
    public const int Abstain = 3;
    public const int NotVoting = 4;
    public const int Present = 5;

    /// <summary>The name pages and reports use for a choice code.</summary>
    public static string Name(int choice) => choice switch
    {
        Absent => "absent",
        For => "for",
        Against => "against",
        Abstain => "abstain",
        NotVoting => "not_voting",
        Present => "present",
        _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "Unknown roll-call choice."),
    };
}
