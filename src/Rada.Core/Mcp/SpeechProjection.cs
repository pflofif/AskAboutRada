using Rada.Core.Pages;

namespace Rada.Core.Mcp;

/// <summary>
/// Speeches as search_speeches and get_speech answer: the paragraphs verbatim, each with its <c>segment_id</c> to cite.
/// </summary>
public static class SpeechProjection
{
    public static IReadOnlyList<string> ParagraphColumns { get; } = ["segment_id", "text", "stage_directions"];

    /// <summary>A speech of a page together with its debate.</summary>
    public sealed record Candidate(StagePage Stage, SpeechPage Speech);

    /// <summary>The speeches of a page that a filter keeps, in the order of the debates and of the speeches in them.</summary>
    public static IReadOnlyList<Candidate> Candidates(BillPage page, string? stage, int? speakerRadaId) =>
        [.. page.Stages
            .Where(s => stage is null || s.Stage == stage)
            .OrderBy(s => s.Date).ThenBy(s => s.QuestionId)
            .SelectMany(s => s.Speeches.OrderBy(p => p.Ord).Select(p => new Candidate(s, p)))
            .Where(c => speakerRadaId is not { } id || c.Speech.Speaker.DeputyPage == id || c.Speech.Speaker.RadaIds.Contains(id))];

    /// <summary>
    /// The speeches with at least one paragraph in <paramref name="paragraphs"/> (the ones that matched), paged within
    /// the budget. A speech too long for a page alone keeps its first paragraphs and says how many it left out.
    /// </summary>
    public static SpeechSearchAnswer Search(
        BillPage page,
        IReadOnlyList<Candidate> candidates,
        IReadOnlyDictionary<string, ParagraphText> paragraphs,
        IReadOnlyDictionary<string, object> filter,
        string matching,
        int from,
        McpDataInfo data)
    {
        var factions = McpTerms.FactionNames(page.Factions);
        var hits = candidates
            .Select(c => (c.Stage, c.Speech, Paragraphs: c.Speech.SegmentIds.Where(paragraphs.ContainsKey).Select(id => paragraphs[id]).ToList()))
            .Where(h => h.Paragraphs.Count > 0)
            .Select(h => Hit(h.Stage, h.Speech, h.Paragraphs, factions, int.MaxValue))
            .ToList();

        from = Math.Min(from, hits.Count);
        var count = McpBudget.Fit(hits, from, McpBudget.RowBytes, McpBudget.MaxRows, h => McpBudget.Bytes(h, McpJson.Answers.SpeechHit));
        var shown = hits.Skip(from).Take(count).ToList();
        if (shown.Count == 1 && McpBudget.Bytes(shown[0], McpJson.Answers.SpeechHit) > McpBudget.RowBytes)
        {
            var only = candidates.First(c => c.Speech.SpeechId == shown[0].SpeechId);
            var own = only.Speech.SegmentIds.Where(paragraphs.ContainsKey).Select(id => paragraphs[id]).ToList();
            shown = [Hit(only.Stage, only.Speech, own, factions, McpBudget.RowBytes)];
        }

        var dates = hits.Select(h => h.Date).ToHashSet();
        var transcripts = page.Stages
            .Where(s => dates.Contains(s.Date))
            .SelectMany(s => s.Sittings.Where(x => x.SourceUrl is not null).Select(x => new TranscriptLink(s.Date, x.SourceUrl!)))
            .Distinct()
            .OrderBy(t => t.Date).ThenBy(t => t.Url, StringComparer.Ordinal)
            .ToList();
        return new SpeechSearchAnswer(
            filter,
            page.Family.Key,
            shown,
            hits.Count,
            hits.Sum(h => h.Paragraphs.Count + (h.ParagraphsOmitted ?? 0)),
            from,
            McpCursor.Next([from + count], [hits.Count]),
            matching,
            transcripts,
            Sources.ParlaMint,
            data.Stamp);
    }

    private static SpeechHit Hit(StagePage stage, SpeechPage speech, IReadOnlyList<ParagraphText> paragraphs, IReadOnlyDictionary<int, string> factions, int budget)
    {
        var rows = paragraphs.Select(p => (IReadOnlyList<string>)[p.SegmentId, p.Text]).ToList();
        var kept = rows.Count;
        if (budget < int.MaxValue)
        {
            kept = McpBudget.Fit(rows, 0, budget - 1_000, int.MaxValue, r => McpBudget.Bytes(r, McpJson.Answers.IReadOnlyListString));
        }

        var speaker = speech.Speaker;
        return new SpeechHit(speech.SpeechId, stage.Date, stage.Number, stage.Stage, speaker.Name, speaker.DeputyPage,
            McpTerms.FactionName(factions, speaker.FactionCode), speech.SpeechType, [.. rows.Take(kept)], speech.AmendmentNo,
            kept < rows.Count ? rows.Count - kept : null);
    }

    /// <summary>One speech in full, paragraph by paragraph, paged within the budget.</summary>
    /// <param name="onPage">The speech as its bill page lists it (own votes, alignment), when it has a page.</param>
    public static SpeechAnswer Speech(SpeechText speech, SpeechPage? onPage, int from, McpDataInfo data)
    {
        var factions = McpTerms.FactionNames(speech.Factions);
        var speaker = speech.Speaker;
        var guest = speaker.RadaIds.Count == 0;
        var rows = speech.Paragraphs
            .Select(p => p.Notes.Count == 0 ? (IReadOnlyList<object>)[p.SegmentId, p.Text] : [p.SegmentId, p.Text, p.Notes.ToArray()])
            .ToList();
        from = Math.Min(from, rows.Count);
        var count = McpBudget.Fit(rows, from, McpBudget.RowBytes - 2_000, int.MaxValue, r => McpBudget.Bytes(r, McpJson.Answers.IReadOnlyListObject));
        return new SpeechAnswer(
            new SpeechHeader(
                speech.SpeechId,
                speech.Date,
                onPage?.At ?? (speech.Paragraphs.Count > 0 ? speech.Paragraphs[0].At : null),
                speech.Number,
                speech.Stage,
                speech.QuestionId,
                speech.QuestionTitle,
                speech.SpeechType,
                speech.AmendmentNo,
                speech.Words,
                speaker.Name,
                speaker.DeputyPage,
                McpTerms.FactionName(factions, speaker.FactionCode),
                !guest && speaker.FactionCode is null ? BillProjection.NotADeputy : null,
                guest ? true : null,
                onPage is null ? null : BillProjection.OwnVotes(onPage.OwnVotes),
                onPage is null || onPage.Alignment == "direct" ? null : onPage.Alignment,
                speech.Sittings.FirstOrDefault(s => s.SourceUrl is not null)?.SourceUrl,
                Sources.ParlaMint),
            speech.Paragraphs.Any(p => p.Notes.Count > 0) ? ParagraphColumns : ParagraphColumns.Take(2).ToList(),
            [.. rows.Skip(from).Take(count)],
            rows.Count,
            from,
            McpCursor.Next([from + count], [rows.Count]),
            data.Stamp);
    }
}
