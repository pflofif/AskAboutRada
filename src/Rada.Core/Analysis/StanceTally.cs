namespace Rada.Core.Analysis;

/// <summary>One valid run of the model on a speech, as the tally needs it.</summary>
/// <param name="VerifiedQuotes">Quotes of the run's arguments that passed verification (exact or snapped).</param>
public sealed record StanceRun(int RunNo, StanceLabel Label, StanceTarget Target, int VerifiedQuotes);

/// <param name="RepresentativeRunNo">The run whose rationale and arguments go on the page.</param>
public sealed record StanceResult(StanceLabel Label, StanceTarget Target, int AgreementRuns, int TotalRuns, int RepresentativeRunNo);

/// <summary>
/// The stance of a speech from k runs (design M3 §7). A speech not about the subject (procedure, another bill)
/// has no stance on it, whatever label the model gave: such a run counts as unclear. The label is the majority;
/// a tie is unclear; pro or con agreed by fewer than 60 % of the runs is unclear too.
/// </summary>
public static class StanceTally
{
    public const double MinAgreement = 0.6;

    public static StanceResult? Tally(IReadOnlyList<StanceRun> runs)
    {
        if (runs.Count == 0)
        {
            return null;
        }

        var counts = runs
            .GroupBy(Effective)
            .Select(g => (Label: g.Key, Count: g.Count()))
            .OrderByDescending(c => c.Count)
            .ToList();
        var label = counts[0].Label;
        var tie = counts.Count > 1 && counts[1].Count == counts[0].Count;
        if (tie || (label is StanceLabel.Pro or StanceLabel.Con && (double)counts[0].Count / runs.Count < MinAgreement))
        {
            label = StanceLabel.Unclear;
        }

        var agreement = runs.Count(r => Effective(r) == label);

        // The representative run: the final label, the most verified quotes, then the first run.
        var representative = runs
            .OrderByDescending(r => Effective(r) == label)
            .ThenByDescending(r => r.VerifiedQuotes)
            .ThenBy(r => r.RunNo)
            .First();
        var target = runs
            .GroupBy(r => r.Target)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key == representative.Target)
            .First().Key;
        return new StanceResult(label, target, agreement, runs.Count, representative.RunNo);
    }

    private static StanceLabel Effective(StanceRun run) => run.Target == StanceTarget.Bill ? run.Label : StanceLabel.Unclear;
}
