using Rada.Core.Factions;

namespace Rada.Core.Tests.Factions;

public class FactionTimelineTests
{
    // Бойко: OPZZh until the faction broke up, a week non-affiliated, then the new group.
    private static readonly FactionMembership[] Boyko =
    [
        new(325, 0, At("2019-08-29T12:00:00"), At("2019-08-29T13:49:17")),
        new(325, 2, At("2019-08-29T13:49:17"), At("2022-04-14T10:00:00")),
        new(325, 0, At("2022-04-14T10:00:00"), At("2022-04-21T12:00:00")),
        new(325, 9, At("2022-04-21T12:00:00"), null),
    ];

    // Рябуха became Скрипка: the old id's membership is never closed, the new id's starts at the change.
    private static readonly FactionMembership[] Skrypka =
    [
        new(134, 1, At("2019-08-29T14:16:37"), null),
        new(450, 0, At("2021-09-27T15:14:13"), At("2021-10-05T09:00:00")),
        new(450, 1, At("2021-10-05T09:00:00"), null),
    ];

    [Fact]
    public void Membership_covers_its_start_but_not_its_end()
    {
        var timeline = new FactionTimeline(Boyko, []);

        Assert.Equal(2, timeline.FactionAt([325], At("2019-08-29T13:49:17")));
        Assert.Equal(0, timeline.FactionAt([325], At("2022-04-14T10:00:00")));
        Assert.Equal(2, timeline.FactionAt([325], At("2021-07-01T15:40:00")));
        Assert.Equal(9, timeline.FactionAt([325], At("2026-10-16T10:00:00")));
        Assert.Null(timeline.FactionAt([325], At("2019-08-29T11:00:00")));
    }

    [Fact]
    public void No_faction_after_the_mandate_ends_although_the_source_keeps_it_open()
    {
        // Малюська: elected in 2019, the mandate ended the same day; in 2021 he spoke as a minister.
        var timeline = new FactionTimeline(
            [new FactionMembership(221, 1, At("2019-08-29T13:00:00"), null)],
            [new Mandate(221, new DateOnly(2019, 8, 29), new DateOnly(2019, 8, 29))]);

        Assert.Equal(1, timeline.FactionAt([221], At("2019-08-29T23:59:00")));
        Assert.Null(timeline.FactionAt([221], At("2019-08-30T00:00:00")));
        Assert.Null(timeline.FactionAt([221], At("2021-07-01T12:00:00")));
    }

    [Fact]
    public void After_a_change_of_surname_the_membership_that_started_last_wins()
    {
        var timeline = new FactionTimeline(Skrypka, []);

        Assert.Equal(1, timeline.FactionAt([134, 450], At("2021-07-01T12:00:00")));
        Assert.Equal(0, timeline.FactionAt([134, 450], At("2021-09-30T12:00:00")));
        Assert.Equal(1, timeline.FactionAt([134, 450], At("2021-10-05T09:00:00")));
    }

    [Fact]
    public void History_joins_both_ids_into_consecutive_periods()
    {
        var timeline = new FactionTimeline(Skrypka, []);

        Assert.Equal(
            [
                new FactionPeriod(1, At("2019-08-29T14:16:37"), At("2021-09-27T15:14:13")),
                new FactionPeriod(0, At("2021-09-27T15:14:13"), At("2021-10-05T09:00:00")),
                new FactionPeriod(1, At("2021-10-05T09:00:00"), null),
            ],
            timeline.History([134, 450]));
    }

    [Fact]
    public void History_ends_with_the_mandate()
    {
        var timeline = new FactionTimeline(Boyko, [new Mandate(325, new DateOnly(2019, 8, 29), new DateOnly(2023, 1, 13))]);

        var history = timeline.History([325]);

        Assert.Equal([0, 2, 0, 9, null], history.Select(p => p.FactionCode));
        Assert.Equal(new FactionPeriod(null, At("2023-01-14T00:00:00"), null), history[^1]);
    }

    private static DateTime At(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
