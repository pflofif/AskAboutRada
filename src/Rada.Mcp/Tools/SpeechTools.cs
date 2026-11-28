using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>What was said: speeches within a bill family, and one speech in full.</summary>
[McpServerToolType]
internal sealed class SpeechTools(McpData data)
{
    [McpServerTool(Name = "search_speeches", Title = "Search speeches on a bill", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SpeechSearchAnswer))]
    [Description("""
        Paragraphs of the speeches on ONE bill family, verbatim from the transcript, each with its segment_id to cite: filter by words, by speaker and by stage.
        Words match as a case-insensitive substring in Ukrainian, without lemmas: «олігарх» finds «олігархів», but «олігархія» finds only itself, so search with a stem.
        It cannot search across all bills; find the bill first (search_bills). Transcripts end on 2023-11-10. Quote only the text returned, word for word. Paged.
        """)]
    public async Task<CallToolResult> SearchSpeeches(
        [Description("Any registration number of the bill family.")][StringLength(20, MinimumLength = 1)] string bill,
        [Description("Words to find in the paragraphs, 2 to 100 characters; leave out for every paragraph.")][StringLength(100)] string? query = null,
        [Description("Only the speeches of this deputy (rada_id from search_deputies).")] int? speaker_rada_id = null,
        [Description("Only the debates of this stage: R1, R1W, R2, CANCEL, REJECT, REPEAT, ADOPTION or OTHER.")] string? stage = null,
        [Description("next_cursor of the previous page, as it came.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (Args.Number(bill) is { } invalidBill)
        {
            return McpResults.Invalid(invalidBill, "search_bills(query)");
        }

        if (query is not null && Args.Text(query, "query", 2, 100) is { } invalidQuery)
        {
            return McpResults.Invalid(invalidQuery);
        }

        if (!Args.Stage(stage, out var code, out var stageError))
        {
            return McpResults.Invalid(stageError!);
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

        var candidates = SpeechProjection.Candidates(page, code, speaker_rada_id);
        var paragraphs = await data.Store.GetParagraphsAsync([.. candidates.SelectMany(c => c.Speech.SegmentIds)], query, cancellationToken);
        var filter = new Dictionary<string, object>(StringComparer.Ordinal) { ["bill"] = bill };
        if (query is not null)
        {
            filter["query"] = query.Trim();
        }

        if (speaker_rada_id is { } speaker)
        {
            filter["speaker_rada_id"] = speaker;
        }

        if (code is not null)
        {
            filter["stage"] = code;
        }

        var matching = query is null
            ? "every paragraph of the matching speeches"
            : $"paragraphs containing \"{query.Trim()}\" (any case, as a substring)";
        return McpResults.Ok(SpeechProjection.Search(page, candidates, paragraphs, filter, matching, offsets[0], info), McpJson.Answers.SpeechSearchAnswer);
    }

    [McpServerTool(Name = "get_speech", Title = "One speech in full", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SpeechAnswer))]
    [Description("""
        One speech in full, paragraph by paragraph as the transcript has it, each with its segment_id; stage directions from the hall apart. With the speaker's faction at the time and their own votes in the debate.
        Quote only this text, word for word. Long speeches are paged: pass next_cursor back for the rest.
        """)]
    public async Task<CallToolResult> GetSpeech(
        [Description("The speech_id, from get_debate or search_speeches.")][StringLength(200, MinimumLength = 1)] string speech_id,
        [Description("next_cursor of the previous page, as it came.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (Args.Text(speech_id, "speech_id", 1, 200) is { } invalid)
        {
            return McpResults.Invalid(invalid);
        }

        if (McpCursor.Parse(cursor, 1) is not { } offsets)
        {
            return McpResults.Invalid(Args.CursorError);
        }

        var speech = await data.Pages.GetSpeechAsync(speech_id.Trim(), cancellationToken);
        if (speech is null)
        {
            return McpResults.NotFound($"No speech has speech_id {speech_id}.", "get_debate(question_id) or search_speeches(bill) list speeches with their ids");
        }

        var page = speech.FamilyKey is null ? null : await data.FamilyAsync(speech.FamilyKey, cancellationToken);
        var onPage = page?.Stages.SelectMany(s => s.Speeches).FirstOrDefault(s => s.SpeechId == speech.SpeechId);
        var info = await data.InfoAsync(cancellationToken);
        return McpResults.Ok(SpeechProjection.Speech(speech, onPage, offsets[0], info), McpJson.Answers.SpeechAnswer);
    }
}
