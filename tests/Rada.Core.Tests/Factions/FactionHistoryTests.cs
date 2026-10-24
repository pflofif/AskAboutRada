using Rada.Core.Factions;
using Rada.Core.OpenData;

namespace Rada.Core.Tests.Factions;

public class FactionHistoryTests
{
    private static readonly Faction[] Factions =
    [
        new(0, "Позафракційні", FactionKind.None),
        new(2, "Фракція політичної партії \"ОПОЗИЦІЙНА ПЛАТФОРМА-ЗА ЖИТТЯ\"", FactionKind.Faction),
        new(3, "Фракція політичної партії Всеукраїнське об’єднання \"Батьківщина\"", FactionKind.Faction),
        new(9, "Депутатська група \"Платформа за життя та мир\" у Верховній Раді України", FactionKind.Group),
    ];

    private static readonly VoteIdentity[] Identities =
    [
        new(325, "Бойко Юрій Анатолійович"),
        new(134, "Рябуха Тетяна Василівна"),
        new(450, "Скрипка Тетяна Василівна"),
        new(1, "Абдуллін Олександр Рафкатович"),
    ];

    [Fact]
    public void Rows_get_the_roll_call_id_that_carries_the_name_and_the_code_of_the_faction()
    {
        var (memberships, issues) = Build(
            Row("Бойко Юрій Анатолійович", "Фракція політичної партії \"ОПОЗИЦІЙНА ПЛАТФОРМА-ЗА ЖИТТЯ\"", "2019-08-29T13:49:17", "2022-04-14T10:00:00"),
            Row("Бойко Юрій Анатолійович", "Депутатська група \"Платформа за життя та мир\" у Верховній Раді України", "2022-04-21T12:00:00", null));

        Assert.Empty(issues);
        Assert.Equal(
            [new FactionMembership(325, 2, At("2019-08-29T13:49:17"), At("2022-04-14T10:00:00")), new FactionMembership(325, 9, At("2022-04-21T12:00:00"), null)],
            memberships.OrderBy(m => m.From));
    }

    [Fact]
    public void Faction_names_match_despite_different_apostrophes_and_quotes()
    {
        var (memberships, issues) = Build(Row("Абдуллін Олександр Рафкатович", "Фракція політичної партії Всеукраїнське об'єднання «Батьківщина»", "2019-08-29T13:50:13", null));

        Assert.Empty(issues);
        Assert.Equal(3, Assert.Single(memberships).FactionCode);
    }

    [Fact]
    public void Deputy_who_changed_surname_has_memberships_under_both_ids()
    {
        var (memberships, _) = Build(
            Row("Рябуха Тетяна Василівна", "Позафракційні", "2019-08-29T12:00:00", null),
            Row("Скрипка Тетяна Василівна", "Позафракційні", "2021-09-27T15:14:13", null));

        Assert.Equal([134, 450], memberships.Select(m => m.RadaId).Order());
    }

    [Fact]
    public void Unknown_names_and_factions_are_reported_not_guessed()
    {
        var (memberships, issues) = Build(
            Row("Бойко Юрій", "Позафракційні", "2019-08-29T12:00:00", null),
            Row("Абдуллін Олександр Рафкатович", "Депутатська група \"Нова\"", "2019-08-29T12:00:00", null));

        Assert.Empty(memberships);
        Assert.Equal(["no roll-call id carries this name", "unknown faction"], issues.Select(i => i.Problem));
    }

    [Fact]
    public void Name_carried_by_two_ids_is_reported()
    {
        var (memberships, issues) = FactionHistory.Build(
            [Row("Бойко Юрій Анатолійович", "Позафракційні", "2019-08-29T12:00:00", null)],
            [.. Identities, new VoteIdentity(999, "Бойко Юрій Анатолійович")],
            Factions,
            convocation: 9);

        Assert.Empty(memberships);
        Assert.StartsWith("several roll-call ids", Assert.Single(issues).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Overlapping_or_reversed_membership_is_left_out_and_reported()
    {
        var (memberships, issues) = Build(
            Row("Бойко Юрій Анатолійович", "Позафракційні", "2019-08-29T12:00:00", "2019-08-29T13:49:17"),
            Row("Бойко Юрій Анатолійович", "Фракція політичної партії \"ОПОЗИЦІЙНА ПЛАТФОРМА-ЗА ЖИТТЯ\"", "2019-08-29T13:00:00", null),
            Row("Абдуллін Олександр Рафкатович", "Позафракційні", "2019-08-29T13:00:00", "2019-08-29T12:00:00"));

        Assert.Equal(0, Assert.Single(memberships).FactionCode);
        Assert.Equal(2, issues.Count);
        Assert.Contains(issues, i => i.Problem.StartsWith("overlaps", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.Problem == "ends before it starts");
    }

    [Fact]
    public void Rows_of_another_convocation_are_reported()
    {
        var (memberships, issues) = Build(Row("Бойко Юрій Анатолійович", "Позафракційні", "2019-08-29T12:00:00", null) with { Convocation = 8 });

        Assert.Empty(memberships);
        Assert.Equal("convocation 8", Assert.Single(issues).Problem);
    }

    private static (IReadOnlyList<FactionMembership> Memberships, IReadOnlyList<FactionHistoryIssue> Issues) Build(params FactionTransition[] rows) =>
        FactionHistory.Build(rows, Identities, Factions, convocation: 9);

    private static FactionTransition Row(string name, string faction, string from, string? to) =>
        new(9, name, faction, At(from), to is null ? null : At(to));

    private static DateTime At(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
