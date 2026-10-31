using Rada.Core.Analysis;
using static Rada.Core.Analysis.StanceLabel;
using static Rada.Core.Analysis.StanceTarget;

namespace Rada.Core.Tests.Analysis;

public class StanceTallyTests
{
    private static StanceRun[] Runs(params (StanceLabel Label, StanceTarget Target)[] runs) =>
        [.. runs.Select((r, i) => new StanceRun(i, r.Label, r.Target, VerifiedQuotes: 1))];

    [Fact]
    public void Unanimous_runs_give_their_label()
    {
        Assert.Equal(new StanceResult(Pro, Bill, 3, 3, 0), StanceTally.Tally(Runs((Pro, Bill), (Pro, Bill), (Pro, Bill))));
    }

    [Fact]
    public void Majority_of_three_wins()
    {
        var result = StanceTally.Tally(Runs((Con, Bill), (Pro, Bill), (Con, Bill)))!;

        Assert.Equal((Con, 2, 3), (result.Label, result.AgreementRuns, result.TotalRuns));
    }

    [Fact]
    public void Tie_is_unclear()
    {
        Assert.Equal((Unclear, 0), (StanceTally.Tally(Runs((Pro, Bill), (Con, Bill)))!.Label, StanceTally.Tally(Runs((Pro, Bill), (Con, Bill)))!.AgreementRuns));
        Assert.Equal(Unclear, StanceTally.Tally(Runs((Pro, Bill), (Con, Bill), (Neutral, Bill)))!.Label);
    }

    [Fact]
    public void Pro_agreed_by_fewer_than_60_percent_of_runs_is_unclear()
    {
        var result = StanceTally.Tally(Runs((Pro, Bill), (Pro, Bill), (Con, Bill), (Neutral, Bill), (Conditional, Bill)))!;

        Assert.Equal((Unclear, 0, 5), (result.Label, result.AgreementRuns, result.TotalRuns));
    }

    [Fact]
    public void Neutral_needs_only_a_majority()
    {
        Assert.Equal(Neutral, StanceTally.Tally(Runs((Neutral, Bill), (Neutral, Bill), (Pro, Bill), (Con, Bill), (Conditional, Bill)))!.Label);
    }

    [Fact]
    public void Speech_not_about_the_subject_has_no_stance_on_it()
    {
        // The model says con, but about the procedure: that is no stance on the bill.
        var result = StanceTally.Tally(Runs((Con, Procedure), (Con, Procedure), (Pro, Bill)))!;

        Assert.Equal(new StanceResult(Unclear, Procedure, 2, 3, 0), result);
    }

    [Fact]
    public void Representative_run_has_the_final_label_and_the_most_verified_quotes()
    {
        StanceRun[] runs = [new(0, Con, Bill, 1), new(1, Pro, Bill, 3), new(2, Pro, Bill, 2), new(3, Pro, Bill, 3)];

        Assert.Equal(1, StanceTally.Tally(runs)!.RepresentativeRunNo);
    }

    [Fact]
    public void No_valid_run_gives_no_stance()
    {
        Assert.Null(StanceTally.Tally([]));
    }
}
