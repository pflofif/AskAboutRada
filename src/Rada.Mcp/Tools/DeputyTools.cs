using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>Deputies: find one, see them at a glance, list their votes.</summary>
[McpServerToolType]
internal sealed class DeputyTools(McpData data)
{
    /// <summary>The most votes get_deputy_votes lists on one page.</summary>
    public const int MaxVotes = 50;

    [McpServerTool(Name = "search_deputies", Title = "Search deputies", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DeputySearchAnswer))]
    [Description("""
        Find deputies of the 9th convocation by any name they carried (surname, or surname and given name, in Ukrainian: «Веніславський», «Тимошенко Юлія»).
        Returns candidates with rada_id, mandate and last faction, so namesakes can be told apart; pass rada_id to get_deputy, get_deputy_votes or search_speeches.
        """)]
    public async Task<CallToolResult> SearchDeputies(
        [Description("A name or a part of it in Ukrainian, 2 to 100 characters.")][StringLength(100, MinimumLength = 2)] string query,
        [Description("At most this many deputies, 1 to 10.")][Range(1, 10)] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if ((Args.Text(query, "query", 2, 100) ?? Args.Range(limit, "limit", 1, 10)) is { } invalid)
        {
            return McpResults.Invalid(invalid);
        }

        var hits = await data.Store.SearchDeputiesAsync(query, limit, cancellationToken);
        var info = await data.InfoAsync(cancellationToken);
        return McpResults.Ok(
            new DeputySearchAnswer(query, [.. hits.Select(DeputyProjection.Hit)],
                hits.Count == 0 ? "search_deputies with the surname only, as written in Ukrainian" : "get_deputy(rada_id) for a deputy at a glance",
                info.Stamp),
            McpJson.Answers.DeputySearchAnswer);
    }

    [McpServerTool(Name = "get_deputy", Title = "A deputy at a glance", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DeputyAnswer))]
    [Description("""
        A deputy at a glance: names, mandate, factions over time, choices in roll-call votes by year, how often they voted otherwise than their faction's majority (with the newest such deciding votes), and the bills they spoke on most.
        Voting against the faction majority is a count by a stated rule, not a judgement. Speeches end with the transcripts (2023-11-10); votes go on.
        """)]
    public async Task<CallToolResult> GetDeputy(
        [Description("The deputy's rada_id, from search_deputies.")][Range(1, 100_000)] int rada_id,
        CancellationToken cancellationToken = default)
    {
        var page = await data.DeputyAsync(rada_id, cancellationToken);
        if (page is null)
        {
            return McpResults.NotFound($"No deputy of the 9th convocation has rada_id {rada_id}.", "search_deputies(query) finds a deputy by name");
        }

        var info = await data.InfoAsync(cancellationToken);
        return McpResults.Ok(DeputyProjection.Deputy(page, info), McpJson.Answers.DeputyAnswer);
    }

    [McpServerTool(Name = "get_deputy_votes", Title = "A deputy's votes", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DeputyVotesAnswer))]
    [Description("""
        A deputy's roll-call votes as a table, each with what "for" meant (for_means), the deputy's choice, their faction at the moment of the vote, how many of the faction's members present voted for, and whether the deputy went with or against the faction's majority.
        Filter by bill (any number of the family; then oldest first), by dates, to deciding votes only (for or against a bill, not procedure or amendments), and to votes against the faction majority only. Without bill, newest first. Paged.
        """)]
    public async Task<CallToolResult> GetDeputyVotes(
        [Description("The deputy's rada_id, from search_deputies.")][Range(1, 100_000)] int rada_id,
        [Description("Only the votes on this bill family: any registration number of it.")][StringLength(20)] string? bill = null,
        [Description("Only votes on or after this day, yyyy-MM-dd.")] string? from = null,
        [Description("Only votes on or before this day, yyyy-MM-dd.")] string? to = null,
        [Description("Only the votes that decide a bill: adoption, rejection, resolutions to cancel.")] bool deciding_only = false,
        [Description("Only the votes where the deputy's for / not for differed from the faction's majority.")] bool against_faction_majority = false,
        [Description("At most this many votes, 1 to 50.")][Range(1, MaxVotes)] int limit = MaxVotes,
        [Description("next_cursor of the previous page, as it came.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (Args.Range(limit, "limit", 1, MaxVotes) is { } invalidLimit)
        {
            return McpResults.Invalid(invalidLimit);
        }

        if (!Args.Date(from, "from", out var fromDate, out var fromError))
        {
            return McpResults.Invalid(fromError!);
        }

        if (!Args.Date(to, "to", out var toDate, out var toError))
        {
            return McpResults.Invalid(toError!);
        }

        if (McpCursor.Parse(cursor, 1) is not { } offsets)
        {
            return McpResults.Invalid(Args.CursorError);
        }

        string? familyKey = null;
        var info = await data.InfoAsync(cancellationToken);
        if (bill is not null)
        {
            if (Args.Number(bill) is { } invalid)
            {
                return McpResults.Invalid(invalid, "search_bills(query)");
            }

            familyKey = (await data.BillAsync(bill, cancellationToken))?.Family.Key;
            if (familyKey is null)
            {
                return await data.BillNotFoundAsync(bill, info, cancellationToken);
            }
        }

        var ascending = familyKey is not null;
        var votes = await data.Store.GetDeputyVotesAsync(rada_id, familyKey, fromDate, toDate, deciding_only, against_faction_majority, ascending, offsets[0], limit,
            cancellationToken);
        if (votes is null)
        {
            return McpResults.NotFound($"No deputy of the 9th convocation has rada_id {rada_id}.", "search_deputies(query) finds a deputy by name");
        }

        var filter = new Dictionary<string, object>(StringComparer.Ordinal);
        if (familyKey is not null)
        {
            filter["bill"] = familyKey;
        }

        if (fromDate is { } f)
        {
            filter["from"] = f;
        }

        if (toDate is { } t)
        {
            filter["to"] = t;
        }

        if (deciding_only)
        {
            filter["deciding_only"] = true;
        }

        if (against_faction_majority)
        {
            filter["against_faction_majority"] = true;
        }

        // Titles of many bills can outgrow the budget before the rows do: drop rows from the end until it fits.
        var answer = DeputyProjection.Votes(votes, filter, ascending, offsets[0], info);
        while (votes.Votes.Count > 1 && McpBudget.Bytes(answer, McpJson.Answers.DeputyVotesAnswer) > McpBudget.MaxBytes)
        {
            var kept = votes.Votes.Take(votes.Votes.Count * 3 / 4).ToList();
            var families = kept.Select(v => v.FamilyKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
            votes = votes with
            {
                Votes = kept,
                FamilyTitles = votes.FamilyTitles.Where(p => families.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            };
            answer = DeputyProjection.Votes(votes, filter, ascending, offsets[0], info);
        }

        return McpResults.Ok(answer, McpJson.Answers.DeputyVotesAnswer);
    }
}
