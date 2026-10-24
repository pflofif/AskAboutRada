using Rada.Core.OpenData;

namespace Rada.Core.Tests.OpenData;

public class DeputyRosterTests
{
    private static readonly DeputyProfile Sirko = Profile(21134, [410, 467], "Сірко", "Юлія", "Леонідівна");
    private static readonly DeputyProfile Kovalenko = Profile(21136, [467], "Коваленко", "Анна", "Миколаївна");

    private static readonly VoteIdentity[] Identities =
    [
        new(234, "Коваленко Анна Миколаївна"),
        new(410, "Клименко Юлія Леонідівна"),
        new(467, "Сірко Юлія Леонідівна"),
    ];

    [Fact]
    public void Deputy_who_changed_surname_keeps_both_ids()
    {
        var (rows, _) = DeputyRoster.Build(Identities, [Sirko, Kovalenko]);

        Assert.Same(Sirko, rows.Single(r => r.RadaId == 410).Profile);
        Assert.Same(Sirko, rows.Single(r => r.RadaId == 467).Profile);
    }

    [Fact]
    public void Wrong_id_claim_is_rejected_and_the_real_id_is_repaired_by_full_name()
    {
        var (rows, issues) = DeputyRoster.Build(Identities, [Sirko, Kovalenko]);

        Assert.Same(Kovalenko, rows.Single(r => r.RadaId == 234).Profile);
        Assert.Contains(issues, i => i is { RadaId: 467, PortalId: 21136 } && i.Resolution.StartsWith("rejected", StringComparison.Ordinal));
        Assert.Contains(issues, i => i is { RadaId: 234, PortalId: 21136 } && i.Resolution.StartsWith("repaired", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_roll_call_id_gets_a_row_even_without_a_profile()
    {
        var (rows, _) = DeputyRoster.Build([.. Identities, new(999, "Невідомий Іван Іванович")], [Sirko]);

        Assert.Equal(4, rows.Count);
        Assert.Null(rows.Single(r => r.RadaId == 999).Profile);
    }

    private static DeputyProfile Profile(int portalId, int[] radaIds, string last, string first, string patronymic) =>
        new(portalId, radaIds, last, first, patronymic, $"{last} {first} {patronymic}", null, null, null, null);
}
