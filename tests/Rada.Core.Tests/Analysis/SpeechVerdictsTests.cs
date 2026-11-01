using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

public class SpeechVerdictsTests
{
    private static readonly SpeechParagraph[] Speech =
    [
        Paragraph("s.p1", "Шановні колеги, фракція [ФРАКЦІЯ] підтримає цей законопроект у першому читанні.", "Шановні колеги, фракція \"Голос\" підтримає цей законопроект у першому читанні."),
        Paragraph("s.p2", "Він нарешті обмежить вплив олігархів на медіа і на політичні партії."),
    ];

    [Fact]
    public void Stance_is_the_tally_and_the_rationale_is_the_representative_runs()
    {
        var verdict = SpeechVerdicts.Build(Speech,
        [
            Run(1, StanceLabel.Pro, "Підтримує в першому читанні.", ("p1", "підтримає цей законопроект у першому читанні")),
            Run(2, StanceLabel.Con, "Проти.", ("p2", "обмежить вплив олігархів на медіа")),
            Run(3, StanceLabel.Pro, "Закликає підтримати.", ("p1", "підтримає цей законопроект у першому читанні"), ("p2", "обмежить вплив олігархів на медіа")),
        ])!;

        Assert.Equal((StanceLabel.Pro, 2, 3, 3), (verdict.Stance.Label, verdict.Stance.AgreementRuns, verdict.Stance.TotalRuns, verdict.Stance.RepresentativeRunNo));
        Assert.Equal("Закликає підтримати.", verdict.Rationale);
        Assert.Equal([(1, 0), (2, 0), (3, 0), (3, 1)], verdict.Arguments.Select(a => (a.RunNo, a.Ord)));
    }

    [Fact]
    public void Quotes_are_checked_against_the_paragraph_they_were_found_in()
    {
        var verdict = SpeechVerdicts.Build(Speech,
        [
            Run(1, StanceLabel.Pro, "Підтримує.",
                ("p1", "фракція [ФРАКЦІЯ] підтримає цей законопроект"),
                ("p1", "обмежить вплив олігархів на медіа"),
                ("p2", "олігархи захопили всі телеканали країни")),
        ])!;

        var (masked, relocated, invented) = (verdict.Arguments[0], verdict.Arguments[1], verdict.Arguments[2]);
        Assert.Equal((QuoteVerification.Exact, "s.p1", "фракція \"Голос\" підтримає цей законопроект"), (masked.Check.Verification, masked.SegmentId, masked.Check.Quote));
        Assert.Equal((QuoteVerification.Exact, "s.p2", "relocated"), (relocated.Check.Verification, relocated.SegmentId, relocated.Check.Note));
        Assert.Equal((QuoteVerification.Rejected, (string?)null), (invented.Check.Verification, invented.SegmentId));
    }

    [Fact]
    public void No_runs_give_no_verdict() => Assert.Null(SpeechVerdicts.Build(Speech, []));

    private static SpeechParagraph Paragraph(string segmentId, string masked, string? original = null)
    {
        original ??= masked;
        var start = masked.IndexOf("[ФРАКЦІЯ]", StringComparison.Ordinal);
        IReadOnlyList<MaskSpan> spans = start < 0 ? [] : [new MaskSpan(start, start + "[ФРАКЦІЯ]".Length, start, start + "\"Голос\"".Length)];
        return new SpeechParagraph(segmentId, original, new MaskedText(masked, spans));
    }

    private static RunOutput Run(int runNo, StanceLabel label, string rationale, params (string Paragraph, string Text)[] quotes) => new(runNo, new SpeechAnalysisOutput(
        [.. quotes.Select(q => new ArgumentOutput("Твердження.", ArgumentPolarity.Pro, new QuoteOutput(q.Paragraph, q.Text)))],
        new StanceOutput(rationale, ["p1"], StanceTarget.Bill, label)));
}
