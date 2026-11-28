using Rada.Core.OpenData;

namespace Rada.Core.Votes;

/// <summary>How a faction's members voted in one vote, by faction at the time of the vote.</summary>
public sealed record FactionVoteCounts(int For, int Against, int Abstain, int NotVoting, int Absent)
{
    /// <summary>Members who were in the hall: everyone except the absent.</summary>
    public int Present => For + Against + Abstain + NotVoting;
}

public enum FactionVerdict
{
    /// <summary>The comparison is not defined: absent, non-affiliated, too few present, or a tie.</summary>
    NotCounted,
    WithMajority,
    AgainstMajority,
}

/// <summary>
/// Whether a deputy voted with the majority of their faction (docs/en/design.md §1, the deputy page).
/// <para>
/// A decision needs 226 votes "за"; "проти", "утримався" and "не голосував" have the same effect.
/// So the comparison is "за" against "не за" among the faction's members present at the vote,
/// the deputy included. The majority is more than half of them. Votes where the deputy was absent,
/// was non-affiliated, where fewer than <see cref="MinimumPresent"/> members were present, or
/// where the faction split evenly are not counted.
/// </para>
/// </summary>
public static class FactionMajority
{
    /// <summary>Identifier of this rule, stored with every number it produced.</summary>
    public const string Rule = "for_vs_not_for_among_present_v1";

    public const int MinimumPresent = 5;

    public const int NonAffiliated = 0;

    public static FactionVerdict Compare(int choice, int factionCode, FactionVoteCounts faction)
    {
        if (choice is < VoteChoice.For or > VoteChoice.NotVoting || factionCode == NonAffiliated || faction.Present < MinimumPresent)
        {
            return FactionVerdict.NotCounted;
        }

        var notFor = faction.Present - faction.For;
        if (faction.For == notFor)
        {
            return FactionVerdict.NotCounted;
        }

        var majorityFor = faction.For > notFor;
        return (choice == VoteChoice.For) == majorityFor ? FactionVerdict.WithMajority : FactionVerdict.AgainstMajority;
    }
}
