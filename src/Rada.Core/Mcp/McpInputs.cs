using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Core.Mcp;

// What the MCP server reads besides the stored pages: rows of a few tables, read by Rada.Data and projected here.

/// <summary>What the data is and what it covers: the stamp of every answer and the coverage it states.</summary>
/// <param name="ParlaMintEdition">The edition of ParlaMint-UA the transcripts come from, such as 4.0.1.</param>
public sealed record McpDataInfo(
    string? PipelineVersion,
    DateTimeOffset? BuiltAt,
    IReadOnlyDictionary<string, string> Snapshots,
    string? ParlaMintEdition,
    DateOnly? TranscriptsFrom,
    DateOnly? TranscriptsTo,
    DateOnly? VotesFrom,
    DateOnly? VotesTo)
{
    public DataStamp Stamp { get; } = McpTerms.Stamp(PipelineVersion, BuiltAt);

    /// <summary>Transcripts 2019-08-29…2023-11-10 (ParlaMint-UA 4.0.1).</summary>
    public string TranscriptPeriod =>
        $"Transcripts {Iso(TranscriptsFrom)}…{Iso(TranscriptsTo)}" + (ParlaMintEdition is null ? "" : $" (ParlaMint-UA {ParlaMintEdition})");

    public static string Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "?";
}

/// <summary>One roll-call vote with everything get_vote shows.</summary>
/// <param name="Number">The number of the agenda question the vote belongs to.</param>
/// <param name="Stage">The stage of the debate the vote belongs to, when it belongs to one.</param>
/// <param name="Tallies">By faction at the time of the vote, the largest faction first.</param>
/// <param name="FactionNames">Short names of every faction, by code.</param>
public sealed record VoteFacts(
    int VoteEventId,
    DateTime At,
    string Title,
    string? Kind,
    int? Polarity,
    int? AmendmentNo,
    IReadOnlyList<int?> Result,
    bool? Adopted,
    string? AnchorSegmentId,
    string? Number,
    string? FamilyKey,
    string? Stage,
    string? TranscriptUrl,
    IReadOnlyList<FactionTally> Tallies,
    IReadOnlyList<RollCallEntry> RollCall,
    IReadOnlyDictionary<int, string> FactionNames);

/// <param name="FactionCode">The official membership at the time of the vote; <c>null</c> when none covers it.</param>
/// <param name="PortalFactionCode">The faction code the portal wrote in the roll-call file: not used, only counted when it differs.</param>
public sealed record RollCallEntry(int RadaId, string Name, int? FactionCode, int PortalFactionCode, int Choice);

/// <summary>One of a deputy's votes, with the faction at the time and how it voted.</summary>
public sealed record DeputyVoteFacts(
    int VoteEventId,
    DateTime At,
    string? Number,
    string? FamilyKey,
    string? Kind,
    int? Polarity,
    int Choice,
    int? FactionCode,
    FactionVoteCounts? Faction);

/// <summary>A page of a deputy's votes and how many match the filter in all.</summary>
/// <param name="FamilyTitles">The titles of the bill families the shown votes belong to.</param>
/// <param name="Matching">Every vote that matches the filter, when it had to be read whole (the votes against the faction majority).</param>
public sealed record DeputyVotesFacts(
    int RadaId,
    string Name,
    int Total,
    IReadOnlyList<DeputyVoteFacts> Votes,
    IReadOnlyDictionary<string, string> FamilyTitles,
    IReadOnlyDictionary<int, string> FactionNames,
    IReadOnlyList<DeputyVoteFacts>? Matching = null);

/// <summary>A deputy found by name.</summary>
public sealed record DeputyFacts(
    int RadaId,
    string FullName,
    IReadOnlyList<string> OtherNames,
    DateOnly? MandateBegin,
    DateOnly? MandateEnd,
    string? FactionNow,
    int Speeches);

/// <summary>A paragraph of a transcript as said, with its stage directions apart.</summary>
public sealed record ParagraphText(string SegmentId, string Text, IReadOnlyList<string> Notes);
