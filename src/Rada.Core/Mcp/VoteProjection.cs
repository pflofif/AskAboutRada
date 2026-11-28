using System.Globalization;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Core.Mcp;

/// <summary>
/// One roll-call vote as get_vote answers it: the totals, the factions at the moment of the vote, who voted otherwise
/// than their faction's majority (<see cref="FactionMajority"/>), and on request the roll call.
/// </summary>
public static class VoteProjection
{
    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.GetCultureInfo("uk-UA"), ignoreCase: false);

    /// <param name="everyDeputy">List the roll call, paged, instead of only the deputies against their faction's majority.</param>
    /// <param name="faction">Only this faction in the roll call: a short name or a part of it, any case.</param>
    /// <param name="from">The first row of the roll call on this page (from the cursor).</param>
    public static VoteAnswer Vote(VoteFacts vote, McpDataInfo data, bool everyDeputy, string? faction, int from)
    {
        var order = vote.Tallies.Select((t, i) => (t.FactionCode, i)).ToDictionary(x => x.FactionCode ?? -1, x => x.i);
        var counts = vote.Tallies.ToDictionary(t => t.FactionCode ?? -1, t => new FactionVoteCounts(t.For, t.Against, t.Abstain, t.NotVoting, t.Absent));
        string FactionOf(int? code) => McpTerms.FactionName(vote.FactionNames, code) ?? McpTerms.NoFaction;

        var byFaction = vote.Tallies.ToDictionary(
            t => FactionOf(t.FactionCode),
            t => new FactionResult(McpTerms.Result(t), McpTerms.Majority(t.FactionCode, counts[t.FactionCode ?? -1])));

        var roll = vote.RollCall
            .OrderBy(r => order.GetValueOrDefault(r.FactionCode ?? -1, int.MaxValue)).ThenBy(r => r.Name, Names).ThenBy(r => r.RadaId)
            .ToList();
        var against = roll
            .Where(r => r.FactionCode is { } code && counts.TryGetValue(code, out var c) && FactionMajority.Compare(r.Choice, code, c) == FactionVerdict.AgainstMajority)
            .Select(r => (IReadOnlyList<object?>)[r.Name, r.RadaId, FactionOf(r.FactionCode), VoteChoice.Name(r.Choice)])
            .ToList();

        McpTable? rollCall = null;
        string? cursor = null;
        if (everyDeputy)
        {
            var rows = roll
                .Where(r => faction is null || FactionOf(r.FactionCode).Contains(faction, StringComparison.CurrentCultureIgnoreCase))
                .Select(r => (IReadOnlyList<object?>)[r.Name, r.RadaId, FactionOf(r.FactionCode), VoteChoice.Name(r.Choice)])
                .ToList();
            from = Math.Min(from, rows.Count);
            var budget = McpBudget.RowBytes - McpBudget.Bytes(against, McpJson.Answers.IReadOnlyListIReadOnlyListObject) - 2_000;
            var count = McpBudget.Fit(rows, from, budget, maxRows: 500, r => McpBudget.Bytes(r, McpJson.Answers.IReadOnlyListObject));
            rollCall = new McpTable(["name", "rada_id", "faction", "choice"], [.. rows.Skip(from).Take(count)], Sources.Vote);
            cursor = McpCursor.Next([from + count], [rows.Count]);
        }

        var differing = vote.RollCall.Count(r => r.FactionCode is { } code && code != r.PortalFactionCode);
        var note = $"Factions are the {McpTerms.FactionAtVote}, {vote.At:yyyy-MM-dd HH:mm:ss}."
            + (differing == 0 ? "" : $" The faction code in the portal's roll-call file differs for {differing} of {vote.RollCall.Count} deputies (it is not used).");

        IReadOnlyList<string> next = cursor is not null
            ? [$"get_vote({vote.VoteEventId}, deputies=\"all\", cursor=next_cursor) for the rest of the roll call"]
            : everyDeputy
                ? [vote.FamilyKey is null ? "search_bills(query) to find the bill" : $"get_bill(\"{vote.FamilyKey}\") for the bill this vote belongs to"]
                : [$"get_vote({vote.VoteEventId}, deputies=\"all\") lists every deputy with their choice; add faction=\"<name>\" for one faction",
                    vote.FamilyKey is null ? "search_bills(query) to find the bill" : $"get_bill(\"{vote.FamilyKey}\") for the bill this vote belongs to"];

        return new VoteAnswer(
            new VoteHeader(vote.VoteEventId, vote.At, vote.Title, vote.Number, vote.Stage, vote.Kind, McpTerms.ForMeans(vote.Kind, vote.Polarity), vote.Result,
                vote.Adopted, Sources.Vote, vote.AmendmentNo, vote.AnchorSegmentId, vote.TranscriptUrl),
            McpTerms.ResultColumns,
            byFaction,
            new McpTable(["name", "rada_id", "faction", "choice"], against),
            McpTerms.FactionMajorityRule,
            rollCall,
            note,
            cursor,
            next,
            data.Stamp);
    }
}
