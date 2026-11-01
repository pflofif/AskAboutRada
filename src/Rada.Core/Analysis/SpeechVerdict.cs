namespace Rada.Core.Analysis;

/// <summary>A valid output of the model for a speech, as run <see cref="RunNo"/> gave it.</summary>
public sealed record RunOutput(int RunNo, SpeechAnalysisOutput Output);

/// <summary>An argument of a run with its quote checked against the speech.</summary>
/// <param name="Ord">The argument's place in its run, from 0.</param>
/// <param name="SegmentId">The paragraph the quote was found in; null when rejected.</param>
public sealed record VerifiedArgument(int RunNo, int Ord, ArgumentOutput Argument, QuoteCheck Check, string? SegmentId);

/// <summary>What the runs of one speech add up to: the stance, the rationale of the representative run, every argument.</summary>
public sealed record SpeechVerdict(StanceResult Stance, string Rationale, IReadOnlyList<VerifiedArgument> Arguments);

/// <summary>
/// Turns the runs of a speech into its verdict (design M3 §7, §11): every quote is checked against the paragraphs
/// the model saw, the stance is the tally of the runs, and the rationale comes from the run the tally picks.
/// </summary>
public static class SpeechVerdicts
{
    /// <returns>Null when there is no run.</returns>
    public static SpeechVerdict? Build(IReadOnlyList<SpeechParagraph> paragraphs, IReadOnlyList<RunOutput> runs)
    {
        var arguments = runs
            .SelectMany(r => r.Output.Arguments.Select((argument, ord) => Verify(r.RunNo, ord, argument, paragraphs)))
            .ToList();
        var stance = StanceTally.Tally([.. runs.Select(r => new StanceRun(r.RunNo, r.Output.Stance.Label, r.Output.Stance.Target,
            arguments.Count(a => a.RunNo == r.RunNo && a.Check.Verification != QuoteVerification.Rejected)))]);
        return stance is null
            ? null
            : new SpeechVerdict(stance, runs.First(r => r.RunNo == stance.RepresentativeRunNo).Output.Stance.Rationale, arguments);
    }

    private static VerifiedArgument Verify(int runNo, int ord, ArgumentOutput argument, IReadOnlyList<SpeechParagraph> paragraphs)
    {
        var check = QuoteVerifier.Verify(argument.Quote.Paragraph, argument.Quote.Text, paragraphs);
        return new VerifiedArgument(runNo, ord, argument, check, check.Paragraph is { } index ? paragraphs[index].SegmentId : null);
    }
}
