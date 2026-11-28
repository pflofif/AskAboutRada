using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>One roll-call vote.</summary>
[McpServerToolType]
internal sealed class VoteTools(McpData data)
{
    [McpServerTool(Name = "get_vote", Title = "One roll-call vote by faction", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(VoteAnswer))]
    [Description("""
        One roll-call vote: the result, the result of each faction, and the deputies who voted otherwise than their faction's majority ("for" against "not for" among members present).
        Factions are the official membership at the moment of the vote, not today's. for_means says what a vote "for" meant: on a resolution to cancel an adoption or a rejection it is a vote against the bill.
        deputies="all" lists the whole roll call (paged); faction narrows it to one faction.
        """)]
    public async Task<CallToolResult> GetVote(
        [Description("The vote_event_id, from get_bill, get_debate or get_deputy_votes.")][Range(1, int.MaxValue)] int vote_event_id,
        [Description("deviating (default): only those who voted otherwise than their faction's majority; all: the whole roll call.")][AllowedValues("deviating", "all")]
        string deputies = "deviating",
        [Description("With deputies=all, only this faction: its short name or a part of it, such as «Слуга народу» or «Голос».")][StringLength(100)] string? faction = null,
        [Description("next_cursor of the previous page, as it came.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (deputies is not ("deviating" or "all"))
        {
            return McpResults.Invalid("deputies must be deviating or all.");
        }

        if (McpCursor.Parse(cursor, 1) is not { } offsets)
        {
            return McpResults.Invalid(Args.CursorError);
        }

        var vote = await data.Store.GetVoteAsync(vote_event_id, cancellationToken);
        if (vote is null)
        {
            return McpResults.NotFound($"No roll-call vote has vote_event_id {vote_event_id}.", "get_bill(number) or get_debate(question_id) list the votes with their ids");
        }

        var info = await data.InfoAsync(cancellationToken);
        return McpResults.Ok(VoteProjection.Vote(vote, info, deputies == "all", string.IsNullOrWhiteSpace(faction) ? null : faction.Trim(), offsets[0]),
            McpJson.Answers.VoteAnswer);
    }
}
