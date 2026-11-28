using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Bills;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>Bill families: find one, see what happened to it, open one of its debates.</summary>
[McpServerToolType]
internal sealed class BillTools(McpData data)
{
    [McpServerTool(Name = "search_bills", Title = "Search bills", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(BillSearchAnswer))]
    [Description("""
        Find bill families of the Verkhovna Rada (9th convocation, 2019-2026) by registration number (5599, «№ 5599», 5599-П3) or by words of the title, in Ukrainian («олігарх», «мова»).
        Only families that were debated or voted on in plenary are here. A family is the main bill with its alternatives, revisions and resolutions; pass its number to get_bill.
        """)]
    public async Task<CallToolResult> SearchBills(
        [Description("A registration number, or words of the title in Ukrainian; 1 to 100 characters.")][StringLength(100, MinimumLength = 1)] string query,
        [Description("At most this many families, 1 to 10.")][Range(1, 10)] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if ((Args.Text(query, "query", 1, 100) ?? Args.Range(limit, "limit", 1, 10)) is { } invalid)
        {
            return McpResults.Invalid(invalid);
        }

        var parsed = BillQuery.Parse(query);
        var hits = await data.Pages.SearchBillsAsync(parsed, limit, cancellationToken);
        string? note = null;
        if (hits.Count == 0 && parsed.Number is { } number && await data.Store.GetRegisteredBillAsync(number, cancellationToken) is { } registered)
        {
            note = $"{registered.Number} is registered ({registered.Date:yyyy-MM-dd}, «{registered.Title}») but was never debated or voted on in plenary.";
        }

        var info = await data.InfoAsync(cancellationToken);
        return McpResults.Ok(
            new BillSearchAnswer(query, parsed.Number is { } n ? new BillQueryReading(n) : null, [.. hits.Select(BillProjection.Hit)],
                hits.Count == 0 ? "search_bills with other words, or a stem («олігарх» rather than «олігархія»)" : "get_bill(number) for what happened to a family",
                info.Stamp, note),
            McpJson.Answers.BillSearchAnswer);
    }

    [McpServerTool(Name = "get_bill", Title = "What happened to a bill", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(BillAnswer))]
    [Description("""
        What happened to a bill family: the bill (initiator, registration, status), the other members (alternatives, resolutions), the register's steps, and every plenary debate in order with its deciding votes.
        Every vote has for_means: on a resolution to cancel an adoption (5599-П…) or a rejection, "for" is a vote AGAINST the bill. Results are [for, against, abstain, not_voting, absent].
        Then get_debate(question_id) for who spoke and every vote of one debate, get_vote(vote_event_id) for the factions.
        """)]
    public async Task<CallToolResult> GetBill(
        [Description("The registration number of any member of the family: 5599, 5599-1, 5599-П3.")][StringLength(20, MinimumLength = 1)] string number,
        CancellationToken cancellationToken = default)
    {
        if (Args.Number(number) is { } invalid)
        {
            return McpResults.Invalid(invalid, "search_bills(query)");
        }

        var info = await data.InfoAsync(cancellationToken);
        var page = await data.BillAsync(number, cancellationToken);
        return page is null
            ? await data.BillNotFoundAsync(number, info, cancellationToken)
            : McpResults.Ok(BillProjection.Bill(page, info), McpJson.Answers.BillAnswer);
    }

    [McpServerTool(Name = "get_debate", Title = "One debate: speakers and votes", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DebateAnswer))]
    [Description("""
        One plenary debate of a bill: the speeches in order (speaker, faction at the time of the speech, type, a verbatim excerpt, the speaker's own votes) and every vote, the deciding ones with their faction breakdown.
        Give question_id (from get_bill), or number with stage (R1 first reading, R1W first reading and as a whole, R2 second reading, CANCEL resolution to cancel, REJECT, REPEAT, ADOPTION, OTHER) and, when several debates match, date.
        When the arguments match several debates, the answer lists them in matches instead. Paged: pass next_cursor back for the rest.
        for_means says what a vote "for" meant; on CANCEL and REJECT it is a vote against the bill.
        """)]
    public async Task<CallToolResult> GetDebate(
        [Description("The question_id of the debate, from get_bill.")] long? question_id = null,
        [Description("A registration number of the family, when question_id is not given.")][StringLength(20)] string? number = null,
        [Description("The stage: R1, R1W, R2, CANCEL, REJECT, REPEAT, ADOPTION or OTHER.")] string? stage = null,
        [Description("The day of the debate, yyyy-MM-dd.")] string? date = null,
        [Description("next_cursor of the previous page, as it came.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (!Args.Stage(stage, out var code, out var stageError))
        {
            return McpResults.Invalid(stageError!);
        }

        if (!Args.Date(date, "date", out var day, out var dateError))
        {
            return McpResults.Invalid(dateError!);
        }

        if (McpCursor.Parse(cursor, 2) is not { } offsets)
        {
            return McpResults.Invalid(Args.CursorError);
        }

        if (question_id is null && number is null)
        {
            return McpResults.Invalid("Give question_id, or number (with stage and date when needed).", "get_bill(number) lists the debates with their question_id");
        }

        if (number is not null && Args.Number(number) is { } invalid)
        {
            return McpResults.Invalid(invalid, "search_bills(query)");
        }

        var info = await data.InfoAsync(cancellationToken);
        if (question_id is { } id)
        {
            var family = await data.Store.FamilyOfQuestionAsync(id, cancellationToken);
            var familyPage = family is null ? null : await data.FamilyAsync(family, cancellationToken);
            var stages = familyPage?.Stages.Where(s => s.QuestionId == id && (day is null || s.Date == day) && (code is null || s.Stage == code)).ToList() ?? [];
            return stages.Count switch
            {
                0 => McpResults.NotFound($"No debate has question_id {id}{(day is null ? "" : $" on {day:yyyy-MM-dd}")}.", "get_bill(number) lists the debates with their question_id"),
                1 => McpResults.Ok(BillProjection.Debate(familyPage!, stages[0], info, offsets[0], offsets[1]), McpJson.Answers.DebateAnswer),
                _ => McpResults.Ok(BillProjection.Choices(stages, info, $"Question {id} was debated on {stages.Count} days; give date."), McpJson.Answers.DebateAnswer),
            };
        }

        var page = await data.BillAsync(number!, cancellationToken);
        if (page is null)
        {
            return await data.BillNotFoundAsync(number!, info, cancellationToken);
        }

        var matching = BillProjection.Matching(page, number, code, day);
        return matching.Count switch
        {
            0 => McpResults.Ok(BillProjection.Choices(page.Stages, info, "No debate of this family matches the stage and date; these are all of its debates."),
                McpJson.Answers.DebateAnswer),
            1 => McpResults.Ok(BillProjection.Debate(page, matching[0], info, offsets[0], offsets[1]), McpJson.Answers.DebateAnswer),
            _ => McpResults.Ok(BillProjection.Choices(matching, info, $"{matching.Count} debates match; choose one by question_id."), McpJson.Answers.DebateAnswer),
        };
    }
}
