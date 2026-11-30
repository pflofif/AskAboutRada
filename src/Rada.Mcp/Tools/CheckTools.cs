using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>The check of a draft answer: its quotes and vote numbers against the data (docs/en/plans/plugin.md §5).</summary>
[McpServerToolType]
internal sealed class CheckTools(McpData data)
{
    [McpServerTool(Name = "check_answer", Title = "Check the quotes and vote numbers of an answer", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("""
        Call it before showing an answer, with every quote and vote number the answer states: each quote with the segment_id it cites, each number with its vote_event_id (the totals, one faction's numbers, or one deputy's choice).
        It says which quotes are not verbatim or cite another paragraph and which numbers differ from the data, with the transcript's own words and the data's numbers to fix them; fix those, then call it again. Names, dates and prose are not checked. Up to 25 quotes and 30 votes per call.
        """)]
    public async Task<CallToolResult> CheckAnswer(
        [Description("The quotes of the answer: segment_id and text, the words inside the quotation marks as the answer writes them; an ellipsis (…) marks words left out.")]
        IReadOnlyList<QuoteClaim>? quotes = null,
        [Description("The vote numbers of the answer: vote_event_id with any of for, against, abstain, not_voting, absent as the answer states them; add faction for one faction's numbers, or rada_id with choice (for, against, abstain, not_voting, absent) for one deputy.")]
        IReadOnlyList<VoteClaim>? votes = null,
        CancellationToken cancellationToken = default)
    {
        quotes ??= [];
        votes ??= [];
        if (quotes.Count == 0 && votes.Count == 0)
        {
            return McpResults.Invalid("Pass the quotes, the vote numbers or both that the answer states.");
        }

        if (quotes.Count > CheckProjection.MaxQuotes || votes.Count > CheckProjection.MaxVotes)
        {
            return McpResults.Invalid($"At most {CheckProjection.MaxQuotes} quotes and {CheckProjection.MaxVotes} votes per call: split them over several calls.");
        }

        if (quotes.Any(q => q is null || Args.Text(q.SegmentId, "segment_id", 1, 100) is not null || Args.Text(q.Text, "text", 1, CheckProjection.MaxQuoteLength) is not null))
        {
            return McpResults.Invalid($"Every quote needs segment_id (1 to 100 characters) and text (1 to {CheckProjection.MaxQuoteLength} characters).");
        }

        if (votes.Any(v => v is null || v.VoteEventId < 1))
        {
            return McpResults.Invalid("Every vote needs the vote_event_id the tools gave.", "get_bill(number) or get_debate(question_id) list the votes with their ids");
        }

        if (votes.FirstOrDefault(v => CheckProjection.ChoiceKey(v.Choice) is { } c && !CheckProjection.Choices.Contains(c)) is { } badChoice)
        {
            return McpResults.Invalid($"choice must be one of {string.Join(", ", CheckProjection.Choices)}, not \"{badChoice.Choice}\".");
        }

        var speeches = quotes.Count == 0
            ? new Dictionary<string, IReadOnlyList<ParagraphText>>()
            : await data.Store.GetSpeechParagraphsAsync([.. quotes.Select(q => q.SegmentId.Trim()).Distinct(StringComparer.Ordinal)], cancellationToken);
        var found = new Dictionary<int, VoteFacts>();
        foreach (var id in votes.Select(v => v.VoteEventId).Distinct())
        {
            if (await data.Store.GetVoteAsync(id, cancellationToken) is { } vote)
            {
                found[id] = vote;
            }
        }

        var info = await data.InfoAsync(cancellationToken);
        return McpResults.Ok(CheckProjection.Check(quotes, votes, speeches, found, info), McpJson.Answers.CheckAnswer);
    }
}
