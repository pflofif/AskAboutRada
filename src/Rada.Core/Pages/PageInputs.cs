using Rada.Core.Factions;
using Rada.Core.OpenData;
using Rada.Core.Votes;

namespace Rada.Core.Pages;

// Rows the pages are built from, one record per table read set-based by `materialize`.

public sealed record BillRow(
    int BillId,
    string Number,
    string FamilyKey,
    string? Role,
    string Type,
    string Title,
    DateOnly? RegisteredAt,
    string? Initiator,
    string? Rubric,
    string? CurrentPhase,
    DateOnly? CurrentPhaseDate,
    string? SourceUrl);

public sealed record PassingRow(int BillId, int Ord, DateOnly Date, string Title);

/// <param name="Title">The agenda question's title.</param>
public sealed record DebateRow(long QuestionId, DateOnly Date, string FamilyKey, string? Number, string Stage, string Title);

public sealed record SittingRow(long QuestionId, DateOnly Date, string SittingId, string? SourceUrl);

/// <param name="Date">The chronology day the vote belongs to.</param>
public sealed record VoteRow(
    int VoteEventId,
    long QuestionId,
    DateOnly Date,
    DateTime At,
    string Title,
    string? Kind,
    int? Polarity,
    int? AmendmentNo,
    string? TargetNumber,
    int? For,
    int? Against,
    int? Abstain,
    int? NotVoting,
    int? Absent,
    bool? Adopted,
    string? AnchorSegmentId,
    string? RuleId);

/// <param name="FactionCode">Faction at the time of the vote; <c>null</c> for members no membership covers.</param>
public sealed record TallyRow(int VoteEventId, int? FactionCode, FactionVoteCounts Counts);

/// <param name="At">Start of the first utterance; <c>null</c> when the transcript has no time for it.</param>
/// <param name="AllDirect">Every utterance matched a chronology speech event (none was assigned from neighbours).</param>
public sealed record SpeechRow(
    string SpeechId,
    long QuestionId,
    DateOnly Date,
    string PersonId,
    string PersonName,
    int Ord,
    string SpeechType,
    int AmendmentNo,
    int Words,
    IReadOnlyList<string> SegmentIds,
    DateTime? At,
    bool AllDirect,
    string FirstParagraph);

/// <summary>The speaker's roll-call record in a vote that matters for the speech.</summary>
public sealed record OwnVoteRow(string SpeechId, int VoteEventId, int Choice);

public sealed record PersonLinkRow(string PersonId, int RadaId, string Method);

/// <param name="PortalId">The profile id; a deputy who changed surname has one profile and two roll-call ids.</param>
public sealed record DeputyInfo(int RadaId, string FullName, int? PortalId, DateOnly? MandateBegin, DateOnly? MandateEnd, string? ProfileUrl);

/// <summary>The stored analysis of a speech under the configuration the pages show (verify-quotes).</summary>
/// <param name="Label">Null when <paramref name="Status"/> is invalid.</param>
/// <param name="Evidence">The paragraphs the representative run based the stance on, as cited: p1, p2, …</param>
/// <param name="Arguments">The arguments of the representative run, rejected quotes included.</param>
public sealed record SpeechAnalysisRow(
    string SpeechId,
    string Status,
    string? Label,
    string? Target,
    string? Rationale,
    int AgreementRuns,
    int TotalRuns,
    IReadOnlyList<string> Evidence,
    string Model,
    string PromptVersion,
    DateTimeOffset AnalyzedAt,
    IReadOnlyList<AnalysisArgumentRow> Arguments);

/// <param name="Verification">exact | snapped | rejected; a rejected quote has no segment, text or offsets.</param>
public sealed record AnalysisArgumentRow(string Claim, string Polarity, string? SegmentId, string? Quote, int? CharStart, int? CharEnd, string Verification);

/// <summary>Everything the pages are built from.</summary>
public sealed record PageSources(
    IReadOnlyList<BillRow> Bills,
    IReadOnlyList<PassingRow> Passings,
    IReadOnlyList<DebateRow> Debates,
    IReadOnlyList<SittingRow> Sittings,
    IReadOnlyList<VoteRow> Votes,
    IReadOnlyList<TallyRow> Tallies,
    IReadOnlyList<SpeechRow> Speeches,
    IReadOnlyList<OwnVoteRow> OwnVotes,
    IReadOnlyList<PersonLinkRow> PersonLinks,
    IReadOnlyList<DeputyInfo> Deputies,
    IReadOnlyList<FactionMembership> Memberships,
    IReadOnlyList<Faction> Factions,
    IReadOnlyList<SpeechAnalysisRow> Analyses,
    PageProvenance Provenance);
