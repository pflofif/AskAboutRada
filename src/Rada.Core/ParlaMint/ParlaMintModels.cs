using Rada.Core.Names;

namespace Rada.Core.ParlaMint;

public enum SpeakerRole
{
    Chair,
    Regular,
    Guest,
}

/// <summary>One spelling of a person's name, valid for a period (10 persons in ParlaMint-UA changed their name).</summary>
public sealed record PersonName(string Surname, string Forename, string? Patronymic, DateOnly? From, DateOnly? To)
{
    public string FullName => string.Join(' ', new[] { Surname, Forename, Patronymic }.Where(p => !string.IsNullOrEmpty(p)));

    public string ShortKey => ShortNameKey.FromParts(Surname, Forename, Patronymic);

    public bool IsValidOn(DateOnly date) => (From is null || From <= date) && (To is null || date <= To);
}

public sealed record Affiliation(string OrgId, string Role, DateOnly? From, DateOnly? To, string? Term);

/// <param name="PersonId">ParlaMint <c>xml:id</c>, e.g. <c>ДмитроОлександровичРазумков.1983</c>.</param>
/// <param name="Names">Name spellings in source order; the last one is the current name.</param>
/// <param name="BirthDate">Full birth date when the source has one.</param>
/// <param name="BirthYear">Birth year; 20 persons have only the year.</param>
public sealed record Person(
    string PersonId,
    IReadOnlyList<PersonName> Names,
    DateOnly? BirthDate,
    int? BirthYear,
    string? Sex,
    IReadOnlyList<string> PhotoUrls,
    IReadOnlyList<Affiliation> Affiliations)
{
    public PersonName CurrentName => Names[^1];

    public PersonName NameOn(DateOnly date) => Names.FirstOrDefault(n => n.IsValidOn(date)) ?? CurrentName;
}

public sealed record Org(string OrgId, string Kind, string Name, string? Acronym, DateOnly? From, DateOnly? To);

/// <summary>A ParlaMint <c>relation</c>: coalition / opposition (mutual) or renaming / representing (active → passive).</summary>
public sealed record OrgRelation(
    string Relation,
    IReadOnlyList<string> Mutual,
    string? Active,
    string? Passive,
    DateOnly? From,
    DateOnly? To,
    string? Term);

public sealed record Sitting(string SittingId, DateOnly Date, int MeetingNo, int? Term, int? Session, string? SourceUrl);

/// <param name="Text">What was said: the paragraph without inline stage directions, whitespace collapsed.</param>
/// <param name="StartedAt">The last transcript time mark before the paragraph, also inside the utterance.</param>
public sealed record Segment(string SegmentId, int Ord, string Lang, string Text, DateTime? StartedAt);

/// <param name="Ord">Position among the body elements of the sitting, shared with <see cref="StageNote.Ord"/>.</param>
/// <param name="StartedAt">The last transcript time mark before the utterance, Kyiv local time.</param>
/// <param name="TimeExact">The time mark stands directly before the utterance, not somewhere inside the previous one.</param>
public sealed record Utterance(
    string UtteranceId,
    int Ord,
    string? PersonId,
    SpeakerRole Role,
    DateTime? StartedAt,
    bool TimeExact,
    IReadOnlyList<Segment> Segments);

/// <summary>Narration, comments and reactions of the hall: "(Оплески)", "(Шум у залі)", "Веде засідання …".</summary>
public sealed record StageNote(int Ord, string? UtteranceId, string? SegmentId, string Kind, string Text);

public sealed record SittingTranscript(Sitting Sitting, IReadOnlyList<Utterance> Utterances, IReadOnlyList<StageNote> Notes);
