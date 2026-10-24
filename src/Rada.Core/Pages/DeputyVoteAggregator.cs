using Rada.Core.OpenData;
using Rada.Core.Votes;

namespace Rada.Core.Pages;

/// <summary>A vote as the deputy pages need it: what it was and which bill family it decided.</summary>
public sealed record VoteInfo(int VoteEventId, DateTime At, string Title, string? Kind, int? Polarity, string? FamilyKey, string? Number);

/// <summary>
/// Sums a deputy's roll-call records, fed one by one (9.4 million of them, streamed from the
/// database): choices by year and how often the deputy voted otherwise than the majority of their
/// faction (<see cref="FactionMajority"/>), over all votes and over the votes that decide a bill
/// (polarity + or −). Registrations are not votes and are skipped.
/// </summary>
public sealed class DeputyVoteAggregator
{
    /// <summary>
    /// The page lists this many of the newest deviations; a deputy can have more than 1 600, and
    /// the API lists them all page by page.
    /// </summary>
    public const int DeviationsShown = 50;

    private readonly Dictionary<int, VoteInfo> _votes;
    private readonly Dictionary<(int VoteEventId, int FactionCode), FactionVoteCounts> _tallies;
    private readonly Dictionary<int, Totals> _byRadaId = [];

    public DeputyVoteAggregator(IEnumerable<VoteInfo> votes, IEnumerable<TallyRow> tallies)
    {
        _votes = votes.Where(v => v.Kind != "registration").ToDictionary(v => v.VoteEventId);
        _tallies = tallies
            .Where(t => t.FactionCode is not null)
            .ToDictionary(t => (t.VoteEventId, t.FactionCode!.Value), t => t.Counts);
    }

    /// <param name="factionCode">The deputy's faction at the time of the vote.</param>
    public void Add(int radaId, int voteEventId, int choice, int? factionCode)
    {
        if (!_votes.TryGetValue(voteEventId, out var vote) || choice is < VoteChoice.Absent or > VoteChoice.NotVoting)
        {
            return;
        }

        if (!_byRadaId.TryGetValue(radaId, out var totals))
        {
            _byRadaId[radaId] = totals = new Totals();
        }

        if (!totals.ByYear.TryGetValue(vote.At.Year, out var year))
        {
            totals.ByYear[vote.At.Year] = year = new int[VoteChoice.NotVoting + 1];
        }

        year[choice]++;

        if (factionCode is not { } code || !_tallies.TryGetValue((voteEventId, code), out var faction))
        {
            return;
        }

        var verdict = FactionMajority.Compare(choice, code, faction);
        if (verdict == FactionVerdict.NotCounted)
        {
            return;
        }

        var against = verdict == FactionVerdict.AgainstMajority;
        totals.All.Add(against);
        if (vote.Polarity is 1 or -1)
        {
            totals.Key.Add(against);
            if (against)
            {
                totals.KeyDeviations.Add(new DeviationVote(vote.VoteEventId, vote.At, vote.Title, vote.Kind, vote.FamilyKey, vote.Number,
                    VoteChoice.Name(choice), code, faction.For, faction.Present));
            }
        }
    }

    /// <summary>The summary of one person, over all their roll-call ids.</summary>
    public DeputyVotes Summary(IReadOnlyCollection<int> radaIds)
    {
        var totals = radaIds.Select(id => _byRadaId.GetValueOrDefault(id)).OfType<Totals>().ToList();
        var years = totals
            .SelectMany(t => t.ByYear)
            .GroupBy(y => y.Key)
            .OrderBy(g => g.Key)
            .Select(g => new YearTally(g.Key,
                g.Sum(y => y.Value[VoteChoice.For]), g.Sum(y => y.Value[VoteChoice.Against]), g.Sum(y => y.Value[VoteChoice.Abstain]),
                g.Sum(y => y.Value[VoteChoice.NotVoting]), g.Sum(y => y.Value[VoteChoice.Absent])))
            .ToList();

        return new DeputyVotes(
            years,
            new FactionAgreement(
                new Ratio(totals.Sum(t => t.All.Deviations), totals.Sum(t => t.All.Counted)),
                new Ratio(totals.Sum(t => t.Key.Deviations), totals.Sum(t => t.Key.Counted)),
                FactionMajority.Rule),
            [.. totals.SelectMany(t => t.KeyDeviations).OrderByDescending(d => d.At).ThenByDescending(d => d.VoteEventId).Take(DeviationsShown)],
            Sources.Vote);
    }

    private sealed class Totals
    {
        public Dictionary<int, int[]> ByYear { get; } = [];

        public Counter All { get; } = new();

        public Counter Key { get; } = new();

        public List<DeviationVote> KeyDeviations { get; } = [];
    }

    private sealed class Counter
    {
        public int Counted { get; private set; }

        public int Deviations { get; private set; }

        public void Add(bool deviation)
        {
            Counted++;
            if (deviation)
            {
                Deviations++;
            }
        }
    }
}
