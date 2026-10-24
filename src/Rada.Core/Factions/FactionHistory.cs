using Rada.Core.Names;
using Rada.Core.OpenData;

namespace Rada.Core.Factions;

/// <summary>A roll-call id in a faction, a group or "Позафракційні" (code 0) between two moments, Kyiv local time.</summary>
/// <param name="To">Exclusive; <c>null</c> while it lasts. The source never closes the last membership, even after the mandate ends.</param>
public sealed record FactionMembership(int RadaId, int FactionCode, DateTime From, DateTime? To)
{
    public bool Covers(DateTime at) => From <= at && (To is null || at < To);
}

/// <summary>A row of the transitions file that was left out, for manual review.</summary>
public sealed record FactionHistoryIssue(string FullName, string FactionName, DateTime From, DateTime? To, string Problem);

/// <summary>
/// Official faction membership from the deputies' transition statements (<c>mps-trans_fr.csv</c>).
/// <para>
/// Roll-call results cannot give it: the portal regenerated the chronology files in 2024–2026 with
/// the membership of that moment, so <c>vote_records.faction_code</c> is the faction at the time
/// the file was written, not at the time of the vote.
/// </para>
/// <para>
/// Rows name the deputy, not the roll-call id. The name an id carries in the roll-call dictionary
/// identifies it; a deputy who changed surname has rows under both names. Rows that match no id or
/// several, name an unknown faction, belong to another convocation, end before they start or
/// overlap an earlier membership of the same id are left out and reported.
/// </para>
/// </summary>
public static class FactionHistory
{
    public static (IReadOnlyList<FactionMembership> Memberships, IReadOnlyList<FactionHistoryIssue> Issues) Build(
        IReadOnlyList<FactionTransition> transitions,
        IReadOnlyList<VoteIdentity> identities,
        IReadOnlyList<Faction> factions,
        int convocation)
    {
        var issues = new List<FactionHistoryIssue>();
        var idsByName = identities.ToLookup(i => Key(i.FullName), i => i.RadaId);
        var codesByName = factions.ToLookup(f => Key(f.Name), f => f.Code);

        var matched = new List<(FactionTransition Row, FactionMembership Membership)>();
        foreach (var row in transitions)
        {
            var ids = idsByName[Key(row.FullName)].Distinct().ToList();
            var codes = codesByName[Key(row.FactionName)].Distinct().ToList();
            var problem =
                row.Convocation != convocation ? $"convocation {row.Convocation}"
                : ids.Count == 0 ? "no roll-call id carries this name"
                : ids.Count > 1 ? $"several roll-call ids carry this name: {string.Join(' ', ids)}"
                : codes.Count != 1 ? "unknown faction"
                : row.To <= row.From ? "ends before it starts"
                : null;

            if (problem is null)
            {
                matched.Add((row, new FactionMembership(ids[0], codes[0], row.From, row.To)));
            }
            else
            {
                issues.Add(Issue(row, problem));
            }
        }

        var memberships = new List<FactionMembership>(matched.Count);
        foreach (var id in matched.GroupBy(m => m.Membership.RadaId))
        {
            FactionMembership? previous = null;
            foreach (var (row, membership) in id.OrderBy(m => m.Membership.From))
            {
                if (previous is not null && (previous.To is null || membership.From < previous.To))
                {
                    issues.Add(Issue(row, $"overlaps the membership from {previous.From:yyyy-MM-ddTHH:mm:ss}"));
                    continue;
                }

                memberships.Add(membership);
                previous = membership;
            }
        }

        return (memberships, issues);
    }

    /// <summary>
    /// Words lower-cased, apostrophes unified, quotes and other punctuation dropped: the faction
    /// dictionary writes «об’єднання», the transitions file «об'єднання».
    /// </summary>
    public static string Key(string name) =>
        string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ShortNameKey.NormalizeWord).Where(w => w.Length > 0));

    private static FactionHistoryIssue Issue(FactionTransition row, string problem) => new(row.FullName, row.FactionName, row.From, row.To, problem);
}
