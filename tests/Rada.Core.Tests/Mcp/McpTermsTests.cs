using System.Text.Json;
using Rada.Core.Mcp;
using Rada.Core.Votes;

namespace Rada.Core.Tests.Mcp;

public sealed class McpTermsTests
{
    [Theory]
    [InlineData("cancel_resolution", -1, "against the bill")]
    [InlineData("return_or_reject", -1, "against the bill")]
    [InlineData("basis", 1, "for the bill")]
    [InlineData("whole", 1, "for the bill")]
    [InlineData("amendment", 0, "for the amendment")]
    [InlineData("include_in_agenda", 0, "procedural decision")]
    [InlineData("signal", 0, "signal vote, decides nothing")]
    [InlineData("other", 0, "not classified")]
    public void For_means_says_what_a_vote_for_did_to_the_bill(string kind, int polarity, string meaning) =>
        Assert.Equal(meaning, McpTerms.ForMeans(kind, polarity));

    [Theory]
    [InlineData("1.0.0+77e5ee56de82c1cd3dd501dca601a57fa7c45afa", "1.0.0+77e5ee5")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("", "unknown")]
    public void The_pipeline_version_keeps_seven_characters_of_the_commit(string version, string shortVersion) =>
        Assert.Equal(shortVersion, McpTerms.ShortVersion(version));

    [Fact]
    public void The_build_time_is_written_in_utc_to_the_second() =>
        Assert.Equal("2026-11-17T14:47:39Z", McpTerms.Stamp("1.0.0", new DateTimeOffset(2026, 11, 17, 16, 47, 39, 123, TimeSpan.FromHours(2))).BuiltAt);

    [Fact]
    public void A_faction_majority_is_for_or_not_for_among_the_members_present()
    {
        Assert.Equal("for", McpTerms.Majority(1, new FactionVoteCounts(229, 1, 0, 4, 10)));
        Assert.Equal("not for", McpTerms.Majority(3, new FactionVoteCounts(0, 0, 20, 2, 3)));
    }

    [Fact]
    public void A_faction_majority_is_not_defined_for_a_tie_few_members_present_or_the_non_affiliated()
    {
        Assert.Null(McpTerms.Majority(5, new FactionVoteCounts(5, 5, 0, 0, 2)));
        Assert.Null(McpTerms.Majority(5, new FactionVoteCounts(4, 0, 0, 0, 20)));
        Assert.Null(McpTerms.Majority(FactionMajority.NonAffiliated, new FactionVoteCounts(30, 1, 0, 0, 0)));
        Assert.Null(McpTerms.Majority(null, new FactionVoteCounts(30, 1, 0, 0, 0)));
    }

    [Fact]
    public void A_cursor_carries_the_offsets_of_every_list_until_all_are_read()
    {
        var cursor = McpCursor.Next([25, 17], [28, 17]);

        Assert.Equal("25.17", cursor);
        Assert.Equal([25, 17], McpCursor.Parse(cursor, 2)!);
        Assert.Null(McpCursor.Next([28, 17], [28, 17]));
        Assert.Equal([0, 0], McpCursor.Parse(null, 2)!);
    }

    [Theory]
    [InlineData("25", 2)]
    [InlineData("a.b", 2)]
    [InlineData("-1", 1)]
    [InlineData("99999999", 1)]
    [InlineData("1..2", 2)]
    public void A_cursor_the_server_did_not_give_is_rejected(string cursor, int parts) => Assert.Null(McpCursor.Parse(cursor, parts));

    [Fact]
    public void Paging_moves_on_even_when_one_row_is_larger_than_the_budget()
    {
        IReadOnlyList<int> sizes = [50_000, 10, 10];

        Assert.Equal(1, McpBudget.Fit(sizes, 0, 1_000, 25, size => size));
        Assert.Equal(2, McpBudget.Fit(sizes, 1, 1_000, 25, size => size));
        Assert.Equal(1, McpBudget.Fit(sizes, 1, 1_000, 1, size => size));
    }

    [Fact]
    public void Answers_write_cyrillic_as_is_and_leave_absent_fields_out_but_keep_a_missing_faction()
    {
        var row = new SpeechSummary("id", null, "Тимошенко Юлія Володимирівна", 362, null, "not a deputy on the date", null, "discussion", null, 240, "Шановні друзі",
            "ParlaMint-UA_2021-07-01-m1.u116.p1", null, null);

        var json = JsonSerializer.Serialize(row, McpJson.Answers.SpeechSummary);

        Assert.Contains("\"speaker\":\"Тимошенко Юлія Володимирівна\"", json, StringComparison.Ordinal);
        Assert.Contains("\"faction\":null", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"guest\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"at\"", json, StringComparison.Ordinal);
    }
}
