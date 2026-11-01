using Rada.Analysis;
using Rada.Core.Analysis;
using Rada.Data.Analysis;

namespace Rada.Pipeline.Analysis;

/// <summary>A speech as the model sees it: masked paragraphs, the rendered user message and its cache key.</summary>
internal sealed record PreparedSpeech(AnalysisItem Item, string Message, string InputHash, IReadOnlyList<SpeechParagraph> Paragraphs)
{
    public static PreparedSpeech Prepare(AnalysisItem item, IReadOnlyList<string> factionNames, SpeechPrompt prompt)
    {
        var mask = SpeakerMask.Create(item.SpeakerNames, factionNames);
        List<SpeechParagraph> paragraphs = [.. item.Paragraphs.Select(p => new SpeechParagraph(p.SegmentId, p.Text, mask.Mask(p.Text)))];
        var message = AnalysisInput.Render(item.Subject, [.. paragraphs.Select(p => p.Masked)]);
        return new PreparedSpeech(item, message, prompt.InputHash(message), paragraphs);
    }
}
