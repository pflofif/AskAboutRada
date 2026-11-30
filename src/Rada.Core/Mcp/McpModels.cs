using System.Text.Json.Serialization;

namespace Rada.Core.Mcp;

// The answers of the MCP server (docs/en/plans/mcp.md §9): projections of the stored pages and of a few tables, shaped
// for a language model rather than for a person. Compact JSON, snake_case, Cyrillic as is, absent fields left out;
// tables as columns and rows where the rows are many and alike. Data (quotes, titles, faction names) is never
// translated. Times are Kyiv local time without an offset, as on the pages.

/// <summary>Which build of the data an answer comes from, so that it can be cited and reproduced.</summary>
/// <param name="Version">The pipeline version that built the pages, with the commit cut to seven characters.</param>
/// <param name="BuiltAt">When the pages were built, UTC.</param>
/// <param name="Contract">The version of the answers' contract (<see cref="McpTerms.Contract"/>), which a client's instructions are written for.</param>
public sealed record DataStamp(string Version, string? BuiltAt, int Contract);

/// <summary>A table: the column names once, then the rows as arrays in the same order.</summary>
public sealed record McpTable(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, string? Source = null);

/// <summary>A tool call that found nothing or got invalid arguments: what went wrong and what to call instead.</summary>
/// <param name="Error">not_found | invalid_argument | not_served.</param>
public sealed record McpError(string Error, string Message, string? Next = null, RegisteredBill? Registered = null, string? Why = null);

/// <summary>A bill the register knows that has no debate and no roll-call vote in the data.</summary>
public sealed record RegisteredBill(string Number, DateOnly? Date, string? Initiator, string Title, string? CardUrl);

// ── search_bills ─────────────────────────────────────────────────────────────

public sealed record BillSearchAnswer(string Query, BillQueryReading? ReadAs, IReadOnlyList<BillHit> Bills, string Next, DataStamp Data, string? Note = null);

/// <summary>What the query was read as, when it reads as a registration number.</summary>
public sealed record BillQueryReading(string Number);

/// <param name="Number">The family's main number: pass it to get_bill.</param>
/// <param name="FamilyNumbers">How many registration numbers the family has (alternatives, revisions, resolutions).</param>
/// <param name="Transcripts">yes, or "votes only" when no debate of the family has a transcript.</param>
public sealed record BillHit(string Number, string Title, int FamilyNumbers, DateOnly LastDebate, int Debates, int Speeches, string Transcripts);

// ── get_bill ─────────────────────────────────────────────────────────────────

/// <param name="Note">What the register lacks, when it lacks something.</param>
public sealed record BillAnswer(
    BillHeader Bill,
    McpTable Family,
    RegisterSteps RegisterSteps,
    DebateList Debates,
    IReadOnlyList<TranscriptLink> Transcripts,
    string Coverage,
    IReadOnlyList<string> Next,
    DataStamp Data,
    string? Note = null);

/// <param name="Number">The family key: the main bill's number.</param>
public sealed record BillHeader(
    string Number,
    string Title,
    string? Initiator,
    DateOnly? Registered,
    string? Rubric,
    string? Status,
    DateOnly? StatusDate,
    string? CardUrl,
    string Source);

/// <summary>The register's steps of the main bill, oldest first.</summary>
public sealed record RegisterSteps(string Number, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, string Source, int? Omitted = null);

/// <param name="ResultColumns">The order of the numbers in every <c>result</c>.</param>
public sealed record DebateList(IReadOnlyList<string> ResultColumns, IReadOnlyList<DebateSummary> Rows, string Source, int? Omitted = null);

/// <param name="Number">The member of the family the debate was about.</param>
/// <param name="DecidingVotes">The votes that decide the bill (for or against it), not procedure and not amendments.</param>
public sealed record DebateSummary(
    long QuestionId,
    DateOnly Date,
    string? Number,
    string Stage,
    string StageName,
    int Speeches,
    int Votes,
    IReadOnlyList<VoteSummary>? DecidingVotes = null);

/// <param name="ForMeans">What a vote "for" meant: for the bill, against the bill (a resolution to cancel, a rejection), for the amendment, a procedural decision.</param>
/// <param name="Result">for, against, abstain, not_voting, absent.</param>
/// <param name="ByFaction">The same numbers by faction, membership at the time of the vote.</param>
public sealed record VoteSummary(
    int VoteEventId,
    DateTime At,
    string? Kind,
    string ForMeans,
    IReadOnlyList<int?> Result,
    bool? Adopted,
    int? AmendmentNo = null,
    IReadOnlyDictionary<string, IReadOnlyList<int>>? ByFaction = null);

/// <summary>The official transcript of a sitting on rada.gov.ua.</summary>
public sealed record TranscriptLink(DateOnly Date, string Url);

// ── get_debate ───────────────────────────────────────────────────────────────

/// <param name="Debate"><c>null</c> when the arguments match several debates: then <paramref name="Matches"/> lists them.</param>
public sealed record DebateAnswer(
    DebateHeader? Debate,
    SpeechList? Speeches,
    VoteList? Votes,
    IReadOnlyList<DebateSummary>? Matches,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor,
    IReadOnlyList<string> Next,
    DataStamp Data,
    string? Note = null);

public sealed record DebateHeader(
    long QuestionId,
    DateOnly Date,
    string? Number,
    string Stage,
    string StageName,
    string Title,
    string? TranscriptUrl,
    string? ParlamintSitting);

/// <param name="From">The position of the first row in the whole list (0-based).</param>
public sealed record SpeechList(string Faction, int Total, int From, IReadOnlyList<SpeechSummary> Rows, string Source);

/// <param name="RadaId">The speaker's deputy page id; <c>null</c> for guests.</param>
/// <param name="Faction">At the time of the speech; <c>null</c> when the speaker was not a deputy then.</param>
/// <param name="Note">Why there is no faction: "not a deputy on the date".</param>
/// <param name="Guest">A speaker who was never a deputy of this convocation (a minister, an official).</param>
/// <param name="ExcerptSegmentId">The paragraph the excerpt comes from, to cite it.</param>
/// <param name="OwnVotes">The speaker's own choice in the deciding votes of this debate and on their amendment, by vote_event_id.</param>
/// <param name="Alignment">fill when the speech was placed in the debate from its neighbours rather than by the chronology.</param>
public sealed record SpeechSummary(
    string SpeechId,
    DateTime? At,
    string Speaker,
    int? RadaId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Faction,
    string? Note,
    bool? Guest,
    string Type,
    int? AmendmentNo,
    int Words,
    string Excerpt,
    string? ExcerptSegmentId,
    IReadOnlyDictionary<string, string>? OwnVotes,
    string? Alignment);

public sealed record VoteList(IReadOnlyList<string> ResultColumns, string Faction, int Total, int From, IReadOnlyList<VoteSummary> Rows, string Source);

// ── get_vote ─────────────────────────────────────────────────────────────────

public sealed record VoteAnswer(
    VoteHeader Vote,
    IReadOnlyList<string> ResultColumns,
    IReadOnlyDictionary<string, FactionResult> ByFaction,
    McpTable AgainstFactionMajority,
    string AgainstFactionMajorityRule,
    McpTable? RollCall,
    string Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor,
    IReadOnlyList<string> Next,
    DataStamp Data);

public sealed record VoteHeader(
    int VoteEventId,
    DateTime At,
    string Title,
    string? Number,
    string? Stage,
    string? Kind,
    string ForMeans,
    IReadOnlyList<int?> Result,
    bool? Adopted,
    string Source,
    int? AmendmentNo = null,
    string? AnchorSegmentId = null,
    string? TranscriptUrl = null);

/// <param name="Majority">for | not for; <c>null</c> when not counted (a tie, fewer than five present, non-affiliated).</param>
public sealed record FactionResult(IReadOnlyList<int> Result, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Majority);

// ── search_deputies, get_deputy, get_deputy_votes ───────────────────────────

public sealed record DeputySearchAnswer(string Query, IReadOnlyList<DeputyHit> Deputies, string Next, DataStamp Data);

/// <param name="Mandate">From and to; the end is <c>null</c> while the mandate lasts.</param>
/// <param name="FactionNow">The last faction of the deputy's history; <c>null</c> after the mandate ended.</param>
public sealed record DeputyHit(
    int RadaId,
    string Name,
    IReadOnlyList<DateOnly?> Mandate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? FactionNow,
    int Speeches,
    IReadOnlyList<string>? OtherNames = null);

public sealed record DeputyAnswer(
    DeputyHeader Deputy,
    McpTable Factions,
    McpTable VotesByYear,
    FactionMajoritySummary AgainstFactionMajority,
    DeputySpeechSummary Speeches,
    string Coverage,
    IReadOnlyList<string> Next,
    DataStamp Data);

public sealed record DeputyHeader(int RadaId, string Name, IReadOnlyList<string> OtherNames, IReadOnlyList<DateOnly?> Mandate, string? ProfileUrl, string Source);

/// <param name="AllVotes">"deviations of counted" over every vote except registrations.</param>
/// <param name="DecidingVotes">The same over the votes that decide a bill.</param>
/// <param name="LatestDeciding">The newest deciding votes against the faction majority.</param>
public sealed record FactionMajoritySummary(string AllVotes, string DecidingVotes, string Rule, McpTable LatestDeciding);

/// <param name="Bills">Bill families the deputy spoke on.</param>
public sealed record DeputySpeechSummary(int Total, int Bills, McpTable TopBills);

public sealed record DeputyVotesAnswer(
    DeputyRef Deputy,
    IReadOnlyDictionary<string, object> Filter,
    IReadOnlyDictionary<string, string> Bills,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows,
    int Total,
    DeviationSummary? Summary,
    int From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor,
    string Order,
    string Faction,
    string Rule,
    string Source,
    DataStamp Data);

public sealed record DeputyRef(int RadaId, string Name);

/// <summary>All the votes against the faction majority at a glance, so that "when" needs no paging through them.</summary>
/// <param name="ByYear">Votes by year.</param>
/// <param name="ByBill">The bill families with the most such votes: [number, votes, last vote].</param>
/// <param name="Bills">Bill families in all.</param>
public sealed record DeviationSummary(IReadOnlyDictionary<string, int> ByYear, McpTable ByBill, int Bills);

// ── search_speeches, get_speech ──────────────────────────────────────────────

public sealed record SpeechSearchAnswer(
    IReadOnlyDictionary<string, object> Filter,
    string Bill,
    IReadOnlyList<SpeechHit> Speeches,
    int TotalSpeeches,
    int TotalParagraphs,
    int From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor,
    string Matching,
    IReadOnlyList<TranscriptLink> Transcripts,
    string Source,
    DataStamp Data);

/// <param name="Paragraphs">[segment_id, text] pairs, the text verbatim from the transcript.</param>
/// <param name="ParagraphsOmitted">Matching paragraphs of this speech left out to keep the answer small: get_speech has them all.</param>
public sealed record SpeechHit(
    string SpeechId,
    DateOnly Date,
    string? Number,
    string Stage,
    string Speaker,
    int? RadaId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Faction,
    string Type,
    IReadOnlyList<IReadOnlyList<string>> Paragraphs,
    int? AmendmentNo = null,
    int? ParagraphsOmitted = null);

public sealed record SpeechAnswer(
    SpeechHeader Speech,
    IReadOnlyList<string> ParagraphColumns,
    IReadOnlyList<IReadOnlyList<object>> Paragraphs,
    int TotalParagraphs,
    int From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor,
    DataStamp Data);

public sealed record SpeechHeader(
    string SpeechId,
    DateOnly Date,
    DateTime? At,
    string? Number,
    string? Stage,
    long QuestionId,
    string Question,
    string Type,
    int? AmendmentNo,
    int Words,
    string Speaker,
    int? RadaId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Faction,
    string? Note,
    bool? Guest,
    IReadOnlyDictionary<string, string>? OwnVotes,
    string? Alignment,
    string? TranscriptUrl,
    string Source);

// ── get_model_conclusions ────────────────────────────────────────────────────

public sealed record ConclusionsAnswer(
    string Warning,
    IReadOnlyList<string> Models,
    IReadOnlyList<string> PromptVersions,
    IReadOnlyDictionary<string, object> Filter,
    IReadOnlyList<string> StanceColumns,
    IReadOnlyList<string> ArgumentColumns,
    IReadOnlyList<SpeechConclusions> Speeches,
    int SpeechesMatching,
    int SpeechesRead,
    int From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor,
    string Source,
    DataStamp Data);

/// <param name="Stance">[label, target, runs agreeing]; <c>null</c> when the model gave no stance.</param>
/// <param name="Arguments">[claim in the model's words, verbatim quote, segment_id, polarity, quote check].</param>
public sealed record SpeechConclusions(
    string SpeechId,
    DateOnly Date,
    string Stage,
    string? Number,
    string Speaker,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Faction,
    IReadOnlyList<string>? Stance,
    string? StanceRationale,
    IReadOnlyList<IReadOnlyList<string>> Arguments);

// ── get_coverage ─────────────────────────────────────────────────────────────

public sealed record CoverageAnswer(
    string? PipelineVersion,
    string? BuiltAt,
    IReadOnlyDictionary<string, string> Snapshots,
    IReadOnlyList<DateOnly?> Transcripts,
    IReadOnlyList<DateOnly?> Votes,
    int Convocation,
    IReadOnlyDictionary<string, int> Counts,
    IReadOnlyDictionary<string, string> Rules,
    ModelConclusionsCoverage ModelConclusions,
    IReadOnlyDictionary<string, string> Licences,
    string ReportErrors,
    DataStamp Data);

/// <param name="Served">Whether get_model_conclusions is offered by this server.</param>
/// <param name="SpeechesRead">Speeches with a valid analysis on the pages.</param>
public sealed record ModelConclusionsCoverage(bool Served, string What, IReadOnlyList<string> Models, int SpeechesRead, int Bills, bool MeasuredByAPerson, string? Why = null);

// ── check_answer ─────────────────────────────────────────────────────────────

/// <summary>A quotation of a draft answer: the words inside the quotation marks and the paragraph cited for them.</summary>
/// <param name="Text">The quoted words as the answer writes them; an ellipsis marks words left out.</param>
public sealed record QuoteClaim(string SegmentId, string Text);

/// <summary>
/// The numbers a draft answer states about one vote: its totals, one faction's numbers (<paramref name="Faction"/>),
/// or one deputy's choice (<paramref name="RadaId"/> with <paramref name="Choice"/>). Only the numbers given are checked.
/// </summary>
/// <param name="Choice">for | against | abstain | not_voting | absent.</param>
public sealed record VoteClaim(
    int VoteEventId,
    string? Faction = null,
    int? RadaId = null,
    int? For = null,
    int? Against = null,
    int? Abstain = null,
    int? NotVoting = null,
    int? Absent = null,
    string? Choice = null);

/// <param name="AllMatch">Every quote is verbatim in the paragraph it cites and every number is the data's.</param>
/// <param name="Checked">Quotes and votes checked.</param>
/// <param name="Problems">Quotes and votes to fix before the answer is shown.</param>
public sealed record CheckAnswer(
    bool AllMatch,
    int Checked,
    int Problems,
    IReadOnlyList<QuoteVerdict> Quotes,
    IReadOnlyList<VoteVerdict> Votes,
    IReadOnlyList<string> ResultColumns,
    string Next,
    DataStamp Data);

/// <param name="Verdict">verbatim | verbatim_in_another_paragraph | not_verbatim | paragraph_not_found | empty.</param>
/// <param name="SegmentIdFound">The paragraph of the same speech that has the words, when it is not the cited one: cite it instead.</param>
/// <param name="Transcript">The transcript's own words nearest to a quote that is close but not verbatim: quote these instead.</param>
public sealed record QuoteVerdict(string SegmentId, string Verdict, string? SegmentIdFound = null, string? Transcript = null);

/// <param name="Verdict">match | mismatch | vote_not_found | faction_not_found | not_in_roll_call | nothing_to_check.</param>
/// <param name="Wrong">The numbers that differ from the data, by their names in result_columns, or choice.</param>
/// <param name="Result">The data's numbers in the order of result_columns: the vote's, or the faction's.</param>
/// <param name="Choice">The deputy's choice in the roll call.</param>
/// <param name="Factions">The factions of the vote, by the names the tools use, when the one given was not found.</param>
public sealed record VoteVerdict(
    int VoteEventId,
    string Verdict,
    string? Faction = null,
    int? RadaId = null,
    IReadOnlyList<string>? Wrong = null,
    IReadOnlyList<int?>? Result = null,
    string? Choice = null,
    IReadOnlyList<string>? Factions = null);
