using System.Globalization;
using System.Text.RegularExpressions;

namespace Rada.Core.Alignment;

/// <summary>A paragraph where the chair reads a result: "За-275".</summary>
public sealed record Tally(string SegmentId, int For, DateTime? At);

public sealed record VoteMoment(int VoteEventId, int? For, DateTime At);

public sealed record VoteAnchor(int VoteEventId, string SegmentId);

/// <summary>
/// Places roll-call votes in the transcript (docs/en/algorithms.md §3): each "За-NNN" paragraph is paired with a
/// vote of the same day with the same number of "for" votes within <see cref="Window"/>. The pairing is
/// one-to-one and monotonic, which resolves the ambiguous cases, such as runs of amendment votes
/// with equal results.
/// </summary>
public static partial class VoteAnchors
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(300);

    public static bool TryParseTally(string text, out int votesFor)
    {
        var match = TallyPattern().Match(text);
        votesFor = match.Success ? int.Parse(match.Groups["for"].Value, CultureInfo.InvariantCulture) : 0;
        return match.Success;
    }

    public static IReadOnlyList<VoteAnchor> Anchor(IReadOnlyList<Tally> tallies, IReadOnlyList<VoteMoment> votes)
    {
        int n = tallies.Count, m = votes.Count;
        var g = new double[n + 1, m + 1];
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                g[i, j] = Math.Max(Math.Max(g[i - 1, j], g[i, j - 1]), g[i - 1, j - 1] + Score(tallies[i - 1], votes[j - 1]));
            }
        }

        var anchors = new List<VoteAnchor>();
        for (int i = n, j = m; i > 0 && j > 0;)
        {
            var score = Score(tallies[i - 1], votes[j - 1]);
            if (score > 0 && g[i, j] == g[i - 1, j - 1] + score)
            {
                anchors.Add(new VoteAnchor(votes[j - 1].VoteEventId, tallies[i - 1].SegmentId));
                i--;
                j--;
            }
            else if (g[i, j] == g[i - 1, j])
            {
                i--;
            }
            else
            {
                j--;
            }
        }

        anchors.Reverse();
        return anchors;
    }

    private static double Score(Tally tally, VoteMoment vote)
    {
        if (tally.At is not { } at || vote.For != tally.For)
        {
            return 0;
        }

        var delta = Math.Abs((vote.At - at).TotalSeconds);
        return delta > Window.TotalSeconds ? 0 : 1 + 0.5 * (1 - delta / Window.TotalSeconds);
    }

    [GeneratedRegex(@"^\s*За\s*[-–—]\s*(?<for>\d+)")]
    private static partial Regex TallyPattern();
}
