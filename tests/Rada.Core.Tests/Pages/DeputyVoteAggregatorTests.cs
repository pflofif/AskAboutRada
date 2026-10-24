using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Core.Tests.Pages;

public class DeputyVoteAggregatorTests
{
    private const int Servant = 1;

    private static readonly VoteInfo[] Votes =
    [
        new(1, new DateTime(2020, 3, 30, 10, 0, 0), "Закон в цілому", "whole", 1, "2178", "2178-10"),
        new(2, new DateTime(2020, 3, 30, 11, 0, 0), "Поправка 15", "amendment", 0, "2178", "2178-10"),
        new(3, new DateTime(2021, 7, 1, 15, 0, 0), "За основу", "basis", 1, "5599", "5599"),
        new(4, new DateTime(2021, 7, 1, 9, 0, 0), "Реєстрація", "registration", 0, null, null),
    ];

    private static readonly TallyRow[] Tallies =
    [
        new(1, Servant, new FactionVoteCounts(240, 2, 3, 5, 6)),
        new(2, Servant, new FactionVoteCounts(10, 100, 50, 80, 10)),
        new(3, Servant, new FactionVoteCounts(230, 0, 2, 4, 9)),
    ];

    [Fact]
    public void Choices_are_counted_by_year_and_registrations_are_not_votes()
    {
        var aggregator = new DeputyVoteAggregator(Votes, Tallies);
        aggregator.Add(7, 1, VoteChoice.For, Servant);
        aggregator.Add(7, 2, VoteChoice.Absent, Servant);
        aggregator.Add(7, 3, VoteChoice.NotVoting, Servant);
        aggregator.Add(7, 4, VoteChoice.Present, Servant);

        var summary = aggregator.Summary([7]);

        Assert.Equal([new YearTally(2020, 1, 0, 0, 0, 1), new YearTally(2021, 0, 0, 0, 1, 0)], summary.ByYear);
    }

    [Fact]
    public void Deviations_count_over_all_votes_and_list_only_the_votes_that_decide_a_bill()
    {
        var aggregator = new DeputyVoteAggregator(Votes, Tallies);
        aggregator.Add(7, 1, VoteChoice.For, Servant);        // with the majority
        aggregator.Add(7, 2, VoteChoice.For, Servant);        // against the majority, an amendment
        aggregator.Add(7, 3, VoteChoice.NotVoting, Servant);  // against the majority, a bill decided

        var summary = aggregator.Summary([7]);

        Assert.Equal(new Ratio(2, 3), summary.FactionMajority.AllVotes);
        Assert.Equal(new Ratio(1, 2), summary.FactionMajority.KeyVotes);
        var deviation = Assert.Single(summary.KeyDeviations);
        Assert.Equal((3, "not_voting", "5599", 230, 236), (deviation.VoteEventId, deviation.Choice, deviation.FamilyKey, deviation.FactionFor, deviation.FactionPresent));
    }

    [Fact]
    public void Page_lists_the_newest_deviations_while_the_count_covers_all_of_them()
    {
        var votes = Enumerable.Range(1, 60).Select(i => new VoteInfo(i, new DateTime(2022, 1, 1).AddDays(i), $"в цілому {i}", "whole", 1, "1", "1")).ToList();
        var aggregator = new DeputyVoteAggregator(votes, votes.Select(v => new TallyRow(v.VoteEventId, Servant, new FactionVoteCounts(200, 0, 0, 10, 30))));
        foreach (var vote in votes)
        {
            aggregator.Add(7, vote.VoteEventId, VoteChoice.Against, Servant);
        }

        var summary = aggregator.Summary([7]);

        Assert.Equal(new Ratio(60, 60), summary.FactionMajority.KeyVotes);
        Assert.Equal(DeputyVoteAggregator.DeviationsShown, summary.KeyDeviations.Count);
        Assert.Equal(60, summary.KeyDeviations[0].VoteEventId);
    }

    [Fact]
    public void Both_roll_call_ids_of_a_person_are_summed()
    {
        var aggregator = new DeputyVoteAggregator(Votes, Tallies);
        aggregator.Add(134, 1, VoteChoice.For, Servant);
        aggregator.Add(450, 3, VoteChoice.For, Servant);

        var summary = aggregator.Summary([450, 134]);

        Assert.Equal(new Ratio(0, 2), summary.FactionMajority.KeyVotes);
        Assert.Equal(2, summary.ByYear.Sum(y => y.For));
    }

    [Fact]
    public void Votes_without_a_faction_at_the_time_are_counted_by_year_only()
    {
        var aggregator = new DeputyVoteAggregator(Votes, Tallies);
        aggregator.Add(7, 1, VoteChoice.For, FactionMajority.NonAffiliated);
        aggregator.Add(7, 3, VoteChoice.For, null);

        var summary = aggregator.Summary([7]);

        Assert.Equal(new Ratio(0, 0), summary.FactionMajority.AllVotes);
        Assert.Equal(2, summary.ByYear.Sum(y => y.For));
    }
}
