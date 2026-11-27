namespace Rada.Core.Pages;

// Responses of the read-only API besides the stored pages: search hits, a deputy's votes, a speech
// in full and what the site is built from.

/// <summary>A bill family that has a page.</summary>
public sealed record BillSearchHit(string FamilyKey, string Title, IReadOnlyList<string> Numbers, DateOnly LastDate, int Debates, int Speeches);

/// <summary>A bill family whose speeches the pages show the language model's analysis for (M3), with what its page holds.</summary>
/// <param name="Speeches">Speeches on the page, procedural ones included.</param>
/// <param name="Votes">Roll-call votes on the page, over all its debates.</param>
/// <param name="AnalysedSpeeches">Speeches on the page with a valid analysis of the model.</param>
public sealed record AnalysedBill(string FamilyKey, string Title, DateOnly LastDate, int Debates, int Speeches, int Votes, int AnalysedSpeeches);

/// <param name="FactionCode">The last faction of the deputy's history; <c>null</c> after the mandate ended.</param>
public sealed record DeputySearchHit(int RadaId, string FullName, string Names, int Speeches, int? FactionCode, string? FactionShortName);

/// <summary>One page of a deputy's roll-call votes, newest first.</summary>
/// <param name="KeyOnly">Only the votes that decide a bill (polarity + or −).</param>
/// <param name="DeviationsOnly">Only the votes where the deputy voted otherwise than the faction majority.</param>
/// <param name="Total">Votes matching the filter, over all pages.</param>
public sealed record DeputyVoteList(
    int RadaId,
    bool KeyOnly,
    bool DeviationsOnly,
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<DeputyVoteItem> Items,
    IReadOnlyList<FactionInfo> Factions);

/// <param name="FamilyKey">The bill family of the vote's question; <see cref="HasPage"/> tells whether it has a page.</param>
/// <param name="FactionCode">The deputy's faction at the time of the vote.</param>
/// <param name="Verdict">with | against | not_counted: the deputy's "за / не за" against the faction majority.</param>
public sealed record DeputyVoteItem(
    int VoteEventId,
    DateTime At,
    string Title,
    string? Kind,
    int? Polarity,
    string? FamilyKey,
    string? Number,
    bool HasPage,
    string Choice,
    int? FactionCode,
    int? FactionFor,
    int? FactionPresent,
    string Verdict,
    string Source);

/// <summary>A speech in full: its paragraphs as the transcript has them, with stage directions apart.</summary>
public sealed record SpeechText(
    string SpeechId,
    DateOnly Date,
    long QuestionId,
    string QuestionTitle,
    string? FamilyKey,
    string? Number,
    string? Stage,
    string SpeechType,
    int? AmendmentNo,
    int Words,
    SpeakerRef Speaker,
    IReadOnlyList<SittingLink> Sittings,
    IReadOnlyList<SpeechParagraph> Paragraphs,
    IReadOnlyList<FactionInfo> Factions,
    string Source,
    SpeechAnalysisPage? Analysis);

/// <param name="Text">The paragraph as said (<c>segments.text</c>): never rewritten.</param>
/// <param name="Notes">Stage directions inside the paragraph, such as "(Шум у залі)".</param>
public sealed record SpeechParagraph(string SegmentId, string Lang, DateTime? At, string Text, IReadOnlyList<string> Notes);

/// <summary>What the site is built from, and what it covers.</summary>
public sealed record SiteMeta(
    string? PipelineVersion,
    DateTimeOffset? BuiltAt,
    IReadOnlyDictionary<string, string> Snapshots,
    int BillPages,
    int DeputyPages,
    DateOnly? TranscriptsFrom,
    DateOnly? TranscriptsTo,
    DateOnly? VotesFrom,
    DateOnly? VotesTo,
    string QualityReport);
