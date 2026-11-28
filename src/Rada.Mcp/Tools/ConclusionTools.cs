using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>
/// The model's reading of speeches. Registered only when <see cref="McpSettings.ServeModelConclusions"/> is on
/// (docs/en/plans/mcp.md §10): until a person has measured their quality, the public server does not offer them.
/// </summary>
[McpServerToolType]
internal sealed class ConclusionTools(McpData data)
{
    [McpServerTool(Name = "get_model_conclusions", Title = "Model conclusions about speeches (not facts)", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ConclusionsAnswer))]
    [Description("""
        MODEL CONCLUSIONS, NOT FACTS: what a local language model read in the speeches on one bill family: the speaker's stance on the bill (with how many of its runs agreed) and their arguments, each claim in the model's words with a verbatim quote that was checked against the transcript.
        No person has measured the quality of this reading yet: whenever you use it, say that it is a model's reading, and quote only the quote, never the claim, as the speaker's words. A stance is not a vote. Paged.
        """)]
    public async Task<CallToolResult> GetModelConclusions(
        [Description("Any registration number of the bill family.")][StringLength(20, MinimumLength = 1)] string bill,
        [Description("Only the debates of this stage: R1, R1W, R2, CANCEL, REJECT, REPEAT, ADOPTION or OTHER.")] string? stage = null,
        [Description("Only the speeches of this deputy (rada_id from search_deputies).")] int? speaker_rada_id = null,
        [Description("Only the speeches with this stance: pro, con, conditional, neutral or unclear.")][AllowedValues("pro", "con", "conditional", "neutral", "unclear")]
        string? stance = null,
        [Description("Only the arguments of this polarity (pro or con), and the speeches that have one.")][AllowedValues("pro", "con")] string? argument_polarity = null,
        [Description("next_cursor of the previous page, as it came.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (Args.Number(bill) is { } invalidBill)
        {
            return McpResults.Invalid(invalidBill, "search_bills(query)");
        }

        if (!Args.Stage(stage, out var code, out var stageError))
        {
            return McpResults.Invalid(stageError!);
        }

        if (stance is not null && !ConclusionsProjection.Labels.Contains(stance))
        {
            return McpResults.Invalid($"stance must be one of {string.Join(", ", ConclusionsProjection.Labels)}.");
        }

        if (argument_polarity is not null && !ConclusionsProjection.Polarities.Contains(argument_polarity))
        {
            return McpResults.Invalid("argument_polarity must be pro or con.");
        }

        if (McpCursor.Parse(cursor, 1) is not { } offsets)
        {
            return McpResults.Invalid(Args.CursorError);
        }

        var info = await data.InfoAsync(cancellationToken);
        var page = await data.BillAsync(bill, cancellationToken);
        if (page is null)
        {
            return await data.BillNotFoundAsync(bill, info, cancellationToken);
        }

        var filter = new Dictionary<string, object>(StringComparer.Ordinal) { ["bill"] = page.Family.Key };
        if (code is not null)
        {
            filter["stage"] = code;
        }

        if (speaker_rada_id is { } speaker)
        {
            filter["speaker_rada_id"] = speaker;
        }

        if (stance is not null)
        {
            filter["stance"] = stance;
        }

        if (argument_polarity is not null)
        {
            filter["argument_polarity"] = argument_polarity;
        }

        return McpResults.Ok(ConclusionsProjection.Conclusions(page, code, speaker_rada_id, stance, argument_polarity, filter, offsets[0], info),
            McpJson.Answers.ConclusionsAnswer);
    }
}
