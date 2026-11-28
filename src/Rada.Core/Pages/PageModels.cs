namespace Rada.Core.Pages;

// The page contract: what `materialize` stores, the API serves and the web renders (docs/en/api.md; of the LLM
// fields, so far the analysis of speeches, M3). Every fact carries its source: rada_data (open data registers),
// parlamint (transcripts) or vote (roll-call results); a conclusion of a model is speech_llm.
// Times are Kyiv local time without an offset.

/// <summary>Sources a fact can come from.</summary>
public static class Sources
{
    public const string RadaData = "rada_data";
    public const string ParlaMint = "parlamint";
    public const string Vote = "vote";

    /// <summary>A conclusion of a language model about a speech (M3): not a fact, and labelled so.</summary>
    public const string SpeechLlm = "speech_llm";
}

/// <summary>A faction, a group or "Позафракційні"; pages list the ones they mention and refer to them by code.</summary>
public sealed record FactionInfo(int Code, string Name, string ShortName, string Kind);

/// <summary>What a page was built from.</summary>
/// <param name="FactionSource">Where the faction at a moment comes from (the transitions file, not roll-call codes).</param>
public sealed record PageProvenance(
    string PipelineVersion,
    DateTimeOffset BuiltAt,
    IReadOnlyDictionary<string, string> Snapshots,
    string FactionSource);

// ── Bill family page ─────────────────────────────────────────────────────────

public sealed record BillPage(
    BillFamily Family,
    IReadOnlyList<StagePage> Stages,
    IReadOnlyList<FactionInfo> Factions,
    AlignmentCounts Alignment,
    PageProvenance Provenance);

/// <param name="Title">The main bill's type and title; from the agenda when the bills register lacks the family.</param>
/// <param name="MainNumber"><c>null</c> when the bills register has no member numbered as the family.</param>
public sealed record BillFamily(
    string Key,
    string Title,
    string? MainNumber,
    IReadOnlyList<BillCard> Members,
    IReadOnlyList<PassingStep> Passings,
    string Source);

public sealed record BillCard(
    string Number,
    int BillId,
    string? Role,
    string Type,
    string Title,
    DateOnly? RegisteredAt,
    string? Initiator,
    string? Rubric,
    BillStatus? Status,
    string? CardUrl,
    string Source);

public sealed record BillStatus(string Title, DateOnly? Date);

public sealed record PassingStep(string Number, DateOnly Date, string Title);

/// <summary>One debate: an agenda question taken up on one day, with its stage.</summary>
public sealed record StagePage(
    long QuestionId,
    DateOnly Date,
    string? Number,
    string Stage,
    string Title,
    IReadOnlyList<SittingLink> Sittings,
    IReadOnlyList<VotePage> Votes,
    IReadOnlyList<SpeechPage> Speeches);

/// <param name="SourceUrl">The official stenogram on rada.gov.ua.</param>
public sealed record SittingLink(string SittingId, string? SourceUrl, string Source);

/// <param name="ByFaction">Members by faction at the time of the vote; <see cref="FactionTally.FactionCode"/> refers to <see cref="BillPage.Factions"/>.</param>
public sealed record VotePage(
    int VoteEventId,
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
    string? RuleId,
    IReadOnlyList<FactionTally> ByFaction,
    string Source);

/// <param name="FactionCode"><c>null</c> for members no membership covers at the time of the vote.</param>
public sealed record FactionTally(int? FactionCode, int For, int Against, int Abstain, int NotVoting, int Absent);

/// <param name="Excerpt">The beginning of the first paragraph, verbatim, cut at a word boundary.</param>
/// <param name="Alignment"><c>direct</c> when every utterance matched a chronology speech event, <c>fill</c> when some were assigned from their neighbours.</param>
/// <param name="OwnVotes">The speaker's choice in the votes that decide the bill in this debate, and on their amendment.</param>
public sealed record SpeechPage(
    string SpeechId,
    int Ord,
    DateTime? At,
    string SpeechType,
    int? AmendmentNo,
    int Words,
    IReadOnlyList<string> SegmentIds,
    string Excerpt,
    string Alignment,
    SpeakerRef Speaker,
    IReadOnlyList<OwnVote> OwnVotes,
    SpeechAnalysisPage? Analysis);

/// <summary>
/// What a local language model read in the speech (M3), under the configuration the pages show. A conclusion of a model,
/// not a fact: the site shows it only when asked to, with that label. Only arguments whose quote was found in the
/// transcript are listed, and each quote is the transcript's own text.
/// </summary>
/// <param name="Status">ok; invalid when the model gave no valid output.</param>
/// <param name="Quotes">The quotes of the representative run: found as written, found nearly so, rejected.</param>
public sealed record SpeechAnalysisPage(
    string Status,
    StancePage? Stance,
    IReadOnlyList<ArgumentPage> Arguments,
    QuoteCounts Quotes,
    string Model,
    string PromptVersion,
    DateTimeOffset AnalyzedAt,
    string Source);

/// <param name="Label">pro | con | conditional | neutral | unclear, about the subject of the debate (in a cancellation, the law itself).</param>
/// <param name="Target">bill (about the subject) | procedure | other_bill; a speech not about the subject has no stance on it, so its label is unclear.</param>
/// <param name="AgreementRuns">Runs that gave this label, of <paramref name="TotalRuns"/>.</param>
/// <param name="EvidenceSegmentIds">The paragraphs the stance is based on.</param>
public sealed record StancePage(string Label, string Target, string Rationale, int AgreementRuns, int TotalRuns, IReadOnlyList<string> EvidenceSegmentIds);

/// <param name="Quote">The transcript's text: <c>segments.text</c> from <paramref name="CharStart"/> to <paramref name="CharEnd"/>.</param>
/// <param name="Verification">exact, or snapped when the model's quote differed slightly and was replaced with the transcript's words.</param>
public sealed record ArgumentPage(string Claim, string Polarity, string SegmentId, string Quote, int CharStart, int CharEnd, string Verification);

public sealed record QuoteCounts(int Exact, int Snapped, int Rejected);

/// <param name="RadaIds">Roll-call ids; empty for guests (ministers and others who are not deputies).</param>
/// <param name="DeputyPage">The roll-call id of the speaker's deputy page.</param>
/// <param name="FactionCode">Faction at the time of the speech; <c>null</c> when not a deputy then.</param>
public sealed record SpeakerRef(
    string PersonId,
    string Name,
    IReadOnlyList<int> RadaIds,
    int? DeputyPage,
    int? FactionCode,
    string? LinkMethod,
    string Source);

/// <param name="Choice">for | against | abstain | not_voting | absent.</param>
public sealed record OwnVote(int VoteEventId, string Choice, string Source);

public sealed record AlignmentCounts(int Direct, int Fill);

// ── Deputy page ──────────────────────────────────────────────────────────────

/// <param name="RadaId">The page key: the newest roll-call id of the person.</param>
/// <param name="OtherNames">Earlier names under older roll-call ids.</param>
public sealed record DeputyPage(
    int RadaId,
    IReadOnlyList<int> RadaIds,
    string FullName,
    IReadOnlyList<string> OtherNames,
    string? PersonId,
    DateOnly? MandateBegin,
    DateOnly? MandateEnd,
    string? ProfileUrl,
    IReadOnlyList<FactionSpan> FactionHistory,
    DeputyVotes Votes,
    IReadOnlyList<DeputyBillSpeeches> Bills,
    IReadOnlyList<FactionInfo> Factions,
    PageProvenance Provenance);

/// <param name="FactionCode"><c>null</c> after the mandate ended.</param>
public sealed record FactionSpan(int? FactionCode, DateTime From, DateTime? To, string Source);

/// <param name="ByYear">Choices in every vote except registrations.</param>
/// <param name="FactionMajority">How often the deputy voted otherwise than the majority of their faction (<see cref="Votes.FactionMajority"/>).</param>
/// <param name="KeyDeviations">The newest votes deciding a bill where the deputy voted otherwise than the faction majority (at most <see cref="DeputyVoteAggregator.DeviationsShown"/>).</param>
public sealed record DeputyVotes(
    IReadOnlyList<YearTally> ByYear,
    FactionAgreement FactionMajority,
    IReadOnlyList<DeviationVote> KeyDeviations,
    string Source);

public sealed record YearTally(int Year, int For, int Against, int Abstain, int NotVoting, int Absent);

/// <param name="Rule">Identifier of the counting rule, so that numbers built under different rules are never compared.</param>
public sealed record FactionAgreement(Ratio AllVotes, Ratio KeyVotes, string Rule);

/// <param name="Deviations">Votes where the deputy's "за / не за" differed from the faction majority.</param>
/// <param name="Counted">Votes where the comparison is defined.</param>
public sealed record Ratio(int Deviations, int Counted);

public sealed record DeviationVote(
    int VoteEventId,
    DateTime At,
    string Title,
    string? Kind,
    string? FamilyKey,
    string? Number,
    string Choice,
    int FactionCode,
    int FactionFor,
    int FactionPresent);

/// <summary>A deputy's speeches on one bill family, newest first; families are ordered by the latest speech.</summary>
public sealed record DeputyBillSpeeches(string FamilyKey, string Title, IReadOnlyList<DeputySpeech> Speeches);

/// <param name="Number">The member of the family the debate was about (an alternative, a resolution…).</param>
public sealed record DeputySpeech(
    string SpeechId,
    DateOnly Date,
    string? Number,
    string Stage,
    string SpeechType,
    int? AmendmentNo,
    int Words,
    IReadOnlyList<OwnVote> OwnVotes);
