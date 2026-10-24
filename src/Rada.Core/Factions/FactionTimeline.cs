namespace Rada.Core.Factions;

/// <summary>A roll-call id's mandate; both days are inclusive, <c>null</c> when open.</summary>
public sealed record Mandate(int RadaId, DateOnly? Begin, DateOnly? End);

/// <summary>A person's faction over a period, <c>null</c> when the person was not a deputy.</summary>
/// <param name="To">Exclusive; <c>null</c> while it lasts.</param>
public sealed record FactionPeriod(int? FactionCode, DateTime From, DateTime? To);

/// <summary>
/// The faction a person belonged to at a moment. A person has one roll-call id, or two after a
/// change of surname; outside the mandate there is no faction, although the source keeps the last
/// membership open.
/// </summary>
public sealed class FactionTimeline
{
    private readonly ILookup<int, FactionMembership> _memberships;
    private readonly Dictionary<int, Mandate> _mandates;

    public FactionTimeline(IEnumerable<FactionMembership> memberships, IEnumerable<Mandate> mandates)
    {
        _memberships = memberships.ToLookup(m => m.RadaId);
        _mandates = mandates.ToDictionary(m => m.RadaId);
    }

    /// <summary>
    /// The membership covering <paramref name="at"/> within a mandate. With two ids, the one that
    /// started last wins: the new id's memberships begin at the change of surname, while the old
    /// id's last membership is never closed.
    /// </summary>
    public int? FactionAt(IReadOnlyCollection<int> radaIds, DateTime at) => radaIds
        .Where(id => InMandate(id, at))
        .SelectMany(id => _memberships[id])
        .Where(m => m.Covers(at))
        .MaxBy(m => m.From)
        ?.FactionCode;

    /// <summary>Consecutive periods with the same answer of <see cref="FactionAt"/>, from the first membership on.</summary>
    public IReadOnlyList<FactionPeriod> History(IReadOnlyCollection<int> radaIds)
    {
        var boundaries = new SortedSet<DateTime>();
        foreach (var id in radaIds)
        {
            foreach (var m in _memberships[id])
            {
                boundaries.Add(m.From);
                if (m.To is { } to)
                {
                    boundaries.Add(to);
                }
            }

            if (_mandates.TryGetValue(id, out var mandate))
            {
                if (mandate.Begin is { } begin)
                {
                    boundaries.Add(begin.ToDateTime(TimeOnly.MinValue));
                }

                if (mandate.End is { } end)
                {
                    boundaries.Add(end.AddDays(1).ToDateTime(TimeOnly.MinValue));
                }
            }
        }

        var periods = new List<FactionPeriod>();
        foreach (var from in boundaries)
        {
            var code = FactionAt(radaIds, from);
            if (periods.Count > 0 && periods[^1].FactionCode == code)
            {
                continue;
            }

            if (periods.Count > 0)
            {
                periods[^1] = periods[^1] with { To = from };
            }

            periods.Add(new FactionPeriod(code, from, null));
        }

        // Leading "not a deputy" before the first membership says nothing.
        var first = periods.FindIndex(p => p.FactionCode is not null);
        return first < 0 ? [] : periods.GetRange(first, periods.Count - first);
    }

    private bool InMandate(int radaId, DateTime at) =>
        !_mandates.TryGetValue(radaId, out var mandate)
        || ((mandate.Begin is not { } begin || at >= begin.ToDateTime(TimeOnly.MinValue))
            && (mandate.End is not { } end || at < end.AddDays(1).ToDateTime(TimeOnly.MinValue)));
}
