using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Core.Mcp;

/// <summary>A deputy as search_deputies, get_deputy and get_deputy_votes answer: the stored deputy page and their votes.</summary>
public static class DeputyProjection
{
    /// <summary>How many of the newest deciding votes against the faction majority get_deputy lists.</summary>
    public const int LatestDeviations = 5;

    /// <summary>How many bill families get_deputy lists, those with most of the deputy's speeches first.</summary>
    public const int TopBills = 10;

    public static DeputyHit Hit(DeputyFacts deputy) =>
        new(deputy.RadaId, deputy.FullName, [deputy.MandateBegin, deputy.MandateEnd], deputy.FactionNow, deputy.Speeches,
            deputy.OtherNames.Count == 0 ? null : deputy.OtherNames);

    public static DeputyAnswer Deputy(DeputyPage page, McpDataInfo data)
    {
        var factions = McpTerms.FactionNames(page.Factions);
        var majority = page.Votes.FactionMajority;
        var topBills = page.Bills
            .Select((b, i) => (Bill: b, Order: i))
            .OrderByDescending(b => b.Bill.Speeches.Count).ThenBy(b => b.Order)
            .Take(TopBills)
            .Select(b => (IReadOnlyList<object?>)[b.Bill.FamilyKey, b.Bill.Speeches.Count, b.Bill.Speeches[0].Date, b.Bill.Title])
            .ToList();
        return new DeputyAnswer(
            new DeputyHeader(page.RadaId, page.FullName, page.OtherNames, [page.MandateBegin, page.MandateEnd], page.ProfileUrl, Sources.RadaData),
            new McpTable(["faction", "from", "to"],
                [.. page.FactionHistory.Select(f => (IReadOnlyList<object?>)[McpTerms.FactionName(factions, f.FactionCode) ?? "no faction (mandate ended)", f.From, f.To])],
                Sources.RadaData),
            new McpTable(["year", .. McpTerms.ResultColumns],
                [.. page.Votes.ByYear.Select(y => (IReadOnlyList<object?>)[y.Year, y.For, y.Against, y.Abstain, y.NotVoting, y.Absent])],
                Sources.Vote),
            // A key deviation decides a bill, so its polarity follows from its kind (VoteSemantics): −1 for a
            // cancellation or a rejection, +1 for an adoption.
            new FactionMajoritySummary(
                $"{majority.AllVotes.Deviations} of {majority.AllVotes.Counted}",
                $"{majority.KeyVotes.Deviations} of {majority.KeyVotes.Counted}",
                McpTerms.FactionMajorityRule,
                new McpTable(["vote_event_id", "at", "number", "kind", "for_means", "choice", "faction", "faction_for_of_present"],
                    [.. page.Votes.KeyDeviations.Take(LatestDeviations).Select(d => (IReadOnlyList<object?>)[d.VoteEventId, d.At, d.Number, d.Kind,
                        McpTerms.ForMeans(d.Kind, d.Kind is "cancel_resolution" or "return_or_reject" ? -1 : 1), d.Choice,
                        McpTerms.FactionName(factions, d.FactionCode), $"{d.FactionFor}/{d.FactionPresent}"])],
                    Sources.Vote)),
            new DeputySpeechSummary(page.Bills.Sum(b => b.Speeches.Count), page.Bills.Count,
                new McpTable(["number", "speeches", "last", "title"], topBills, Sources.ParlaMint)),
            $"{data.TranscriptPeriod}: speeches end there. Votes {McpDataInfo.Iso(data.VotesFrom)}…{McpDataInfo.Iso(data.VotesTo)}.",
            [
                "get_deputy_votes(rada_id, bill=..., against_faction_majority=true, deciding_only=true) for the votes themselves",
                "search_speeches(bill, speaker_rada_id=rada_id) for what the deputy said on a bill",
            ],
            data.Stamp);
    }

    /// <param name="filter">The filter as the caller gave it, echoed back.</param>
    /// <param name="ascending">Oldest first (the story of one bill) rather than newest first.</param>
    public static DeputyVotesAnswer Votes(DeputyVotesFacts votes, IReadOnlyDictionary<string, object> filter, bool ascending, int from, McpDataInfo data)
    {
        var rows = votes.Votes.Select(v => (IReadOnlyList<object?>)
        [
            v.VoteEventId, v.At, v.Number, v.Kind, McpTerms.ForMeans(v.Kind, v.Polarity), VoteChoice.Name(v.Choice),
            McpTerms.FactionName(votes.FactionNames, v.FactionCode),
            v.Faction is { } f ? $"{f.For}/{f.Present}" : null,
            Verdict(v),
        ]).ToList();
        var shown = votes.Votes.Count;
        return new DeputyVotesAnswer(
            new DeputyRef(votes.RadaId, votes.Name),
            filter,
            votes.FamilyTitles,
            ["vote_event_id", "at", "number", "kind", "for_means", "choice", "faction", "faction_for_of_present", "vs_faction_majority"],
            rows,
            votes.Total,
            from == 0 && votes.Matching is { Count: > 0 } matching ? Summary(matching) : null,
            from,
            McpCursor.Next([from + shown], [votes.Total]),
            ascending ? "oldest first" : "newest first",
            McpTerms.FactionAtVote,
            "vs_faction_majority: " + McpTerms.FactionMajorityRule + "; null when not counted",
            Sources.Vote,
            data.Stamp);
    }

    /// <summary>How many bill families the summary of the votes against the faction majority lists.</summary>
    public const int SummaryBills = 15;

    /// <summary>The key of votes whose agenda question carries no bill number.</summary>
    public const string NoBillNumber = "no bill number";

    public static DeviationSummary Summary(IReadOnlyList<DeputyVoteFacts> votes)
    {
        var byBill = votes
            .GroupBy(v => v.FamilyKey ?? v.Number ?? NoBillNumber, StringComparer.Ordinal)
            .Select(g => (Number: g.Key, Votes: g.Count(), Last: g.Max(v => v.At)))
            .OrderByDescending(b => b.Votes).ThenByDescending(b => b.Last).ThenBy(b => b.Number, StringComparer.Ordinal)
            .ToList();
        return new DeviationSummary(
            votes.GroupBy(v => v.At.Year).OrderBy(g => g.Key).ToDictionary(g => g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), g => g.Count()),
            new McpTable(["number", "votes", "last"], [.. byBill.Take(SummaryBills).Select(b => (IReadOnlyList<object?>)[b.Number, b.Votes, b.Last])]),
            byBill.Count);
    }

    public static string? Verdict(DeputyVoteFacts vote) =>
        vote is { FactionCode: { } code, Faction: { } faction }
            ? FactionMajority.Compare(vote.Choice, code, faction) switch
            {
                FactionVerdict.WithMajority => "with",
                FactionVerdict.AgainstMajority => "against",
                _ => null,
            }
            : null;
}
