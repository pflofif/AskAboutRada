using Rada.Core.OpenData;
using Rada.Core.Votes;

namespace Rada.Core.Tests.Votes;

public class FactionMajorityTests
{
    private const int ServantOfThePeople = 1;

    // 230 for, 10 not for (against, abstain, not voting), 7 absent.
    private static readonly FactionVoteCounts MostlyFor = new(For: 230, Against: 2, Abstain: 3, NotVoting: 5, Absent: 7);

    [Theory]
    [InlineData(VoteChoice.For, FactionVerdict.WithMajority)]
    [InlineData(VoteChoice.Against, FactionVerdict.AgainstMajority)]
    [InlineData(VoteChoice.Abstain, FactionVerdict.AgainstMajority)]
    [InlineData(VoteChoice.NotVoting, FactionVerdict.AgainstMajority)]
    [InlineData(VoteChoice.Absent, FactionVerdict.NotCounted)]
    public void Only_for_counts_as_for_and_the_absent_are_not_compared(int choice, FactionVerdict expected) =>
        Assert.Equal(expected, FactionMajority.Compare(choice, ServantOfThePeople, MostlyFor));

    [Fact]
    public void When_the_faction_does_not_support_a_bill_not_voting_is_with_the_majority()
    {
        var mostlyNotFor = new FactionVoteCounts(For: 1, Against: 3, Abstain: 2, NotVoting: 20, Absent: 4);

        Assert.Equal(FactionVerdict.WithMajority, FactionMajority.Compare(VoteChoice.NotVoting, 4, mostlyNotFor));
        Assert.Equal(FactionVerdict.AgainstMajority, FactionMajority.Compare(VoteChoice.For, 4, mostlyNotFor));
    }

    [Fact]
    public void Even_split_has_no_majority()
    {
        var split = new FactionVoteCounts(For: 10, Against: 4, Abstain: 3, NotVoting: 3, Absent: 5);

        Assert.Equal(FactionVerdict.NotCounted, FactionMajority.Compare(VoteChoice.For, 5, split));
    }

    [Fact]
    public void Faction_with_fewer_than_five_present_is_not_compared()
    {
        var small = new FactionVoteCounts(For: 3, Against: 0, Abstain: 0, NotVoting: 1, Absent: 20);

        Assert.Equal(FactionVerdict.NotCounted, FactionMajority.Compare(VoteChoice.NotVoting, 7, small));
    }

    [Fact]
    public void Non_affiliated_deputies_have_no_faction_to_compare_with()
    {
        Assert.Equal(FactionVerdict.NotCounted, FactionMajority.Compare(VoteChoice.For, FactionMajority.NonAffiliated, MostlyFor));
    }
}
