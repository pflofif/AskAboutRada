using System.Globalization;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Core.Mcp;

/// <summary>The words the answers use for codes, so that a model never has to look a code up.</summary>
public static class McpTerms
{
    /// <summary>The order of the numbers in every vote result.</summary>
    public static IReadOnlyList<string> ResultColumns { get; } = ["for", "against", "abstain", "not_voting", "absent"];

    /// <summary>The stages a debate can have (docs/en/algorithms.md §6), as tools accept them.</summary>
    public static IReadOnlyList<string> Stages { get; } = ["R1", "R1W", "R2", "CANCEL", "REJECT", "REPEAT", "ADOPTION", "OTHER"];

    /// <summary>The key of members no faction membership covers at the time of a vote.</summary>
    public const string NoFaction = "no faction at the time";

    public const string FactionAtVote = "official membership at the time of the vote";

    public const string FactionAtSpeech = "official membership at the time of the speech";

    /// <summary><see cref="FactionMajority"/> in words.</summary>
    public const string FactionMajorityRule =
        "\"for\" against \"not for\" (against, abstain, not voting) among the faction's members present; the majority is more than half; "
        + "absent deputies, non-affiliated deputies, ties and factions with fewer than 5 present are not counted";

    public static string StageName(string stage) => stage switch
    {
        "R1" => "first reading",
        "R1W" => "first reading and as a whole",
        "R2" => "second reading",
        "CANCEL" => "resolution to cancel the adoption",
        "REJECT" => "return or rejection",
        "REPEAT" => "repeated reading",
        "ADOPTION" => "adoption, stage not stated",
        "OTHER" => "no deciding vote",
        _ => stage,
    };

    /// <summary>
    /// What a vote "for" meant for the bill (<see cref="VoteMeaning.Polarity"/>). On a resolution to cancel an adoption
    /// or a rejection, "for" is a vote against the bill: a model reading the bare "for" would get it backwards.
    /// </summary>
    public static string ForMeans(string? kind, int? polarity) => (kind, polarity) switch
    {
        ("amendment", _) => "for the amendment",
        ("presidential_proposal", _) => "for the President's proposals to the returned law",
        ("repeat_reading", _) => "for a repeated reading",
        ("fix", _) => "for the corrected wording of the adopted law",
        ("signal", _) => "signal vote, decides nothing",
        ("registration", _) => "registration, not a vote",
        ("other", _) or (null, _) => "not classified",
        (_, 1) => "for the bill",
        (_, -1) => "against the bill",
        _ => "procedural decision",
    };

    public static IReadOnlyList<int?> Result(VotePage vote) => [vote.For, vote.Against, vote.Abstain, vote.NotVoting, vote.Absent];

    public static IReadOnlyList<int> Result(FactionTally tally) => [tally.For, tally.Against, tally.Abstain, tally.NotVoting, tally.Absent];

    /// <summary>The pipeline version with the commit cut to seven characters: 1.0.0+77e5ee56… → 1.0.0+77e5ee5.</summary>
    public static string ShortVersion(string? pipelineVersion)
    {
        if (string.IsNullOrEmpty(pipelineVersion))
        {
            return "unknown";
        }

        var plus = pipelineVersion.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 && pipelineVersion.Length > plus + 8 ? pipelineVersion[..(plus + 8)] : pipelineVersion;
    }

    /// <summary>
    /// The version of the answers' contract that a client's instructions (the plugin's skill, plugins/askaboutrada) are
    /// written for, stated in every answer. Raised when a tool or a field they rely on is renamed or removed, or when
    /// they come to rely on a new tool. 1: check_answer.
    /// </summary>
    public const int Contract = 1;

    public static DataStamp Stamp(string? pipelineVersion, DateTimeOffset? builtAt) =>
        new(ShortVersion(pipelineVersion), builtAt?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), Contract);

    /// <summary>The short names of a page's factions by code.</summary>
    public static IReadOnlyDictionary<int, string> FactionNames(IEnumerable<FactionInfo> factions) =>
        factions.GroupBy(f => f.Code).ToDictionary(g => g.Key, g => g.First().ShortName);

    public static string? FactionName(IReadOnlyDictionary<int, string> names, int? code) =>
        code is { } c ? names.TryGetValue(c, out var name) ? name : c.ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>"for" or "not for" when the faction's majority is defined (<see cref="FactionMajority"/>), else <c>null</c>.</summary>
    public static string? Majority(int? factionCode, FactionVoteCounts counts)
    {
        if (factionCode is null or FactionMajority.NonAffiliated || counts.Present < FactionMajority.MinimumPresent)
        {
            return null;
        }

        var notFor = counts.Present - counts.For;
        return counts.For == notFor ? null : counts.For > notFor ? "for" : "not for";
    }
}
