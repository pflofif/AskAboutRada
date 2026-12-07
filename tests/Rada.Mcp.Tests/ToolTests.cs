using System.Text.Json;
using ModelContextProtocol.Client;
using Npgsql;
using Rada.Core.Mcp;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;
using Rada.Data.Mcp;
using Rada.Data.Pages;

namespace Rada.Mcp.Tests;

/// <summary>Every tool end to end on the 5599 fixtures, compared with the stored pages and the tables.</summary>
[Trait("Category", "Integration")]
[Collection(McpServerGroup.Name)]
public sealed class ToolTests(McpFixture fixture) : IAsyncLifetime
{
    private McpClient _client = null!;

    public async Task InitializeAsync() => _client = await McpFixture.ConnectAsync(fixture.Server);

    public async Task DisposeAsync() => await _client.DisposeAsync();

    [Fact]
    public async Task The_bill_overview_has_the_numbers_of_the_stored_page()
    {
        var page = await StoredBillAsync("5599");

        var answer = await CallAsync("get_bill", new() { ["number"] = "5599" });

        Assert.False(answer.IsError, answer.Text);
        var debates = answer.Json.GetProperty("debates").GetProperty("rows");
        Assert.Equal(page.Stages.Count, debates.GetArrayLength());
        var r1 = debates.EnumerateArray().Single(d => d.GetProperty("stage").GetString() == "R1");
        var basis = r1.GetProperty("deciding_votes")[0];
        Assert.Equal(14273, basis.GetProperty("vote_event_id").GetInt32());
        Assert.Equal([275, 39, 19, 8, 81], basis.GetProperty("result").EnumerateArray().Select(v => v.GetInt32()));
        Assert.Equal("for the bill", basis.GetProperty("for_means").GetString());
        Assert.Equal("Президент України", answer.Json.GetProperty("bill").GetProperty("initiator").GetString());
    }

    [Fact]
    public async Task Text_and_structured_content_are_the_same_json_with_cyrillic_as_is()
    {
        var answer = await CallAsync("get_bill", new() { ["number"] = "5599" });

        Assert.NotNull(answer.Result.StructuredContent);
        Assert.True(JsonElement.DeepEquals(answer.Result.StructuredContent.Value, answer.Json));
        Assert.Contains("Президент України", answer.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u04", answer.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5599-1")]
    [InlineData("5599-п")]
    [InlineData("№ 5599")]
    public async Task Any_number_of_the_family_however_typed_finds_the_family(string number)
    {
        var answer = await CallAsync("get_bill", new() { ["number"] = number });

        Assert.Equal("5599", answer.Json.GetProperty("bill").GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_bill_the_data_does_not_have_is_not_found_with_a_next_step()
    {
        var answer = await CallAsync("get_bill", new() { ["number"] = "99999" });

        Assert.True(answer.IsError);
        Assert.Equal("not_found", answer.Json.GetProperty("error").GetString());
        Assert.StartsWith("search_bills", answer.Json.GetProperty("next").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_registered_bill_never_debated_is_not_found_but_described()
    {
        await using (var command = fixture.Database.CreateCommand("""
            INSERT INTO bills (bill_id, number, family_key, role, type, title, registered_at, initiator)
            VALUES (999999901, '99901', '99901', 'main', 'Проект Закону', 'про тестовий законопроект', '2021-06-02', 'Народний депутат України')
            ON CONFLICT DO NOTHING
            """))
        {
            await command.ExecuteNonQueryAsync();
        }

        var answer = await CallAsync("get_bill", new() { ["number"] = "99901" });

        Assert.True(answer.IsError);
        Assert.Equal("про тестовий законопроект", answer.Json.GetProperty("registered").GetProperty("title").GetString());
        Assert.Contains("no plenary debate", answer.Json.GetProperty("why").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("get_bill", "number", "про олігархів")]
    [InlineData("get_debate", "stage", "R9")]
    [InlineData("get_debate", "cursor", "abc")]
    [InlineData("get_deputy_votes", "from", "23.09.2021")]
    [InlineData("search_deputies", "query", "В")]
    [InlineData("get_vote", "deputies", "some")]
    public async Task An_invalid_argument_is_answered_with_a_hint_not_an_exception(string tool, string argument, string value)
    {
        Dictionary<string, object?> arguments = tool switch
        {
            "get_debate" => new() { ["number"] = "5599" },
            "get_deputy_votes" => new() { ["rada_id"] = 200 },
            "get_vote" => new() { ["vote_event_id"] = 15540 },
            _ => [],
        };
        arguments[argument] = value;

        var answer = await CallAsync(tool, arguments);

        Assert.True(answer.IsError);
        Assert.Equal("invalid_argument", answer.Json.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("5599")]
    [InlineData("олігарх")]
    public async Task Search_finds_the_family_by_number_and_by_a_word_of_the_title(string query)
    {
        var answer = await CallAsync("search_bills", new() { ["query"] = query });

        Assert.Contains("5599", answer.Json.GetProperty("bills").EnumerateArray().Select(b => b.GetProperty("number").GetString()));
    }

    [Fact]
    public async Task A_debate_lists_the_speeches_and_votes_of_the_stored_page()
    {
        var stage = (await StoredBillAsync("5599")).Stages.Single(s => s.Stage == "R1" && s.Number == "5599");

        var answer = await CallAsync("get_debate", new() { ["number"] = "5599", ["stage"] = "R1" });

        Assert.Equal(stage.Speeches.Select(s => s.SpeechId), Ids(answer, "speeches", "speech_id"));
        Assert.Equal(stage.Votes.Select(v => v.VoteEventId.ToString(System.Globalization.CultureInfo.InvariantCulture)), Ids(answer, "votes", "vote_event_id"));
        Assert.Equal(JsonValueKind.Null, answer.Json.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task A_debate_is_found_by_its_question_id_too()
    {
        var stage = (await StoredBillAsync("5599")).Stages.Single(s => s.Stage == "R2");

        var answer = await CallAsync("get_debate", new() { ["question_id"] = stage.QuestionId });

        Assert.Equal("R2", answer.Json.GetProperty("debate").GetProperty("stage").GetString());
        Assert.Equal("second reading", answer.Json.GetProperty("debate").GetProperty("stage_name").GetString());
    }

    [Fact]
    public async Task A_number_with_several_debates_lists_them_to_choose_from()
    {
        var answer = await CallAsync("get_debate", new() { ["number"] = "5599" });

        Assert.False(answer.IsError, answer.Text);
        Assert.False(answer.Json.TryGetProperty("debate", out _));
        Assert.True(answer.Json.GetProperty("matches").GetArrayLength() >= 2);
    }

    [Fact]
    public async Task The_pages_of_a_debate_show_every_speech_and_vote_exactly_once()
    {
        var stage = (await StoredBillAsync("5599")).Stages.Single(s => s.Stage == "R2");
        var (speeches, votes) = (new List<string?>(), new List<string?>());
        string? cursor = null;
        do
        {
            var page = await CallAsync("get_debate", new() { ["question_id"] = stage.QuestionId, ["cursor"] = cursor });
            Assert.InRange(page.Bytes, 1, McpBudget.MaxBytes);
            speeches.AddRange(Ids(page, "speeches", "speech_id"));
            votes.AddRange(Ids(page, "votes", "vote_event_id"));
            cursor = page.Json.GetProperty("next_cursor").GetString();
        }
        while (cursor is not null);

        Assert.Equal(stage.Speeches.Select(s => s.SpeechId), speeches);
        Assert.Equal(stage.Votes.Count, votes.Count);
    }

    [Fact]
    public async Task A_vote_splits_by_faction_and_names_who_went_against_the_faction_majority_by_the_rule()
    {
        var answer = await CallAsync("get_vote", new() { ["vote_event_id"] = 15540 });
        var roll = await RollCallAsync(15540);

        var byFaction = answer.Json.GetProperty("by_faction").EnumerateObject().ToList();
        var result = answer.Json.GetProperty("vote").GetProperty("result").EnumerateArray().Select(v => v.GetInt32()).ToList();
        Assert.Equal(result, Enumerable.Range(0, 5).Select(i => byFaction.Sum(f => f.Value.GetProperty("result")[i].GetInt32())));
        var named = answer.Json.GetProperty("against_faction_majority").GetProperty("rows").EnumerateArray().Select(r => r[1].GetInt32()).Order().ToList();
        var tallies = roll.Where(r => r.FactionCode is not null).GroupBy(r => r.FactionCode!.Value).ToDictionary(g => g.Key, g => new FactionVoteCounts(
            g.Count(r => r.Choice == 1), g.Count(r => r.Choice == 2), g.Count(r => r.Choice == 3), g.Count(r => r.Choice == 4), g.Count(r => r.Choice is 0 or 5)));
        var expected = roll.Where(r => r.FactionCode is { } code && FactionMajority.Compare(r.Choice, code, tallies[code]) == FactionVerdict.AgainstMajority)
            .Select(r => r.RadaId).Order().ToList();
        Assert.Equal(expected, named);
        Assert.Contains(200, named);
        Assert.Contains("official membership", answer.Json.GetProperty("note").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_whole_roll_call_shows_every_deputy_once_over_its_pages()
    {
        var expected = (await RollCallAsync(15540)).Select(r => r.RadaId).Order().ToList();
        var seen = new List<int>();
        string? cursor = null;
        do
        {
            var page = await CallAsync("get_vote", new() { ["vote_event_id"] = 15540, ["deputies"] = "all", ["cursor"] = cursor });
            Assert.InRange(page.Bytes, 1, McpBudget.MaxBytes);
            seen.AddRange(page.Json.GetProperty("roll_call").GetProperty("rows").EnumerateArray().Select(r => r[1].GetInt32()));
            cursor = page.Json.GetProperty("next_cursor").GetString();
        }
        while (cursor is not null);

        Assert.Equal(expected, seen.Order());
    }

    [Fact]
    public async Task The_roll_call_narrowed_to_a_faction_has_only_that_faction()
    {
        var answer = await CallAsync("get_vote", new() { ["vote_event_id"] = 15540, ["deputies"] = "all", ["faction"] = "слуга" });

        Assert.Equal(["Слуга народу"], answer.Json.GetProperty("roll_call").GetProperty("rows").EnumerateArray().Select(r => r[2].GetString()).Distinct());
    }

    [Theory]
    [InlineData(14271)]
    [InlineData(14273)]
    [InlineData(15527)]
    [InlineData(15540)]
    public async Task The_roll_call_by_faction_at_the_moment_adds_up_to_the_stored_tallies(int voteEventId)
    {
        var vote = (await new McpStore(fixture.Database.Contexts()).GetVoteAsync(voteEventId, CancellationToken.None))!;

        foreach (var tally in vote.Tallies)
        {
            var members = vote.RollCall.Where(r => r.FactionCode == tally.FactionCode).ToList();
            Assert.Equal(
                [tally.For, tally.Against, tally.Abstain, tally.NotVoting, tally.Absent],
                [members.Count(r => r.Choice == 1), members.Count(r => r.Choice == 2), members.Count(r => r.Choice == 3), members.Count(r => r.Choice == 4),
                    members.Count(r => r.Choice is 0 or 5)]);
        }
    }

    [Fact]
    public async Task An_unknown_vote_is_not_found()
    {
        var answer = await CallAsync("get_vote", new() { ["vote_event_id"] = 1 });

        Assert.Equal("not_found", answer.Json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_deputy_is_found_by_surname_with_the_mandate_and_the_last_faction()
    {
        var answer = await CallAsync("search_deputies", new() { ["query"] = "Веніславський" });

        var deputy = answer.Json.GetProperty("deputies")[0];
        Assert.Equal(285, deputy.GetProperty("rada_id").GetInt32());
        Assert.Equal("2019-08-29", deputy.GetProperty("mandate")[0].GetString());
        Assert.Equal("Слуга народу", deputy.GetProperty("faction_now").GetString());
    }

    [Fact]
    public async Task The_deputy_overview_has_the_numbers_of_the_stored_page()
    {
        var stored = (await new PagesStore(fixture.Database.Contexts()).GetDeputyPageAsync(285, CancellationToken.None))!;
        var page = JsonSerializer.Deserialize(stored.Json, PagesJson.Compact.DeputyPage)!;

        var answer = await CallAsync("get_deputy", new() { ["rada_id"] = 285 });

        var majority = page.Votes.FactionMajority;
        Assert.Equal($"{majority.AllVotes.Deviations} of {majority.AllVotes.Counted}", answer.Json.GetProperty("against_faction_majority").GetProperty("all_votes").GetString());
        Assert.Equal(page.Votes.ByYear.Count, answer.Json.GetProperty("votes_by_year").GetProperty("rows").GetArrayLength());
        Assert.Equal(page.Bills.Sum(b => b.Speeches.Count), answer.Json.GetProperty("speeches").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task An_unknown_deputy_is_not_found()
    {
        var answer = await CallAsync("get_deputy", new() { ["rada_id"] = 99_999 });

        Assert.Equal("not_found", answer.Json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_deputys_votes_on_a_bill_are_in_order_with_the_faction_at_the_moment()
    {
        var answer = await CallAsync("get_deputy_votes", new() { ["rada_id"] = 200, ["bill"] = "5599" });

        var rows = answer.Json.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(rows.Select(r => r[0].GetInt32()).Order(), rows.Select(r => r[0].GetInt32()));
        var basis = rows.Single(r => r[0].GetInt32() == 14273);
        Assert.Equal("against", basis[5].GetString());
        Assert.Equal("Слуга народу", basis[6].GetString());
        Assert.Equal("against", basis[8].GetString());
        Assert.Equal("oldest first", answer.Json.GetProperty("order").GetString());
    }

    [Fact]
    public async Task Filtering_a_deputys_votes_against_the_faction_majority_keeps_only_those()
    {
        var all = await CallAsync("get_deputy_votes", new() { ["rada_id"] = 200 });
        var against = await CallAsync("get_deputy_votes", new() { ["rada_id"] = 200, ["against_faction_majority"] = true });

        var expected = all.Json.GetProperty("rows").EnumerateArray().Where(r => r[8].ValueKind == JsonValueKind.String && r[8].GetString() == "against").Select(r => r[0].GetInt32());
        Assert.Equal(expected, against.Json.GetProperty("rows").EnumerateArray().Select(r => r[0].GetInt32()));
        Assert.NotEmpty(expected);
    }

    [Fact]
    public async Task The_first_page_of_votes_against_the_faction_majority_summarises_them_all()
    {
        var against = await CallAsync("get_deputy_votes", new() { ["rada_id"] = 200, ["against_faction_majority"] = true });
        var plain = await CallAsync("get_deputy_votes", new() { ["rada_id"] = 200 });

        var summary = against.Json.GetProperty("summary");
        Assert.Equal(against.Json.GetProperty("total").GetInt32(), summary.GetProperty("by_year").EnumerateObject().Sum(y => y.Value.GetInt32()));
        Assert.Equal("5599", summary.GetProperty("by_bill").GetProperty("rows")[0][0].GetString());
        Assert.False(plain.Json.TryGetProperty("summary", out _));
    }

    [Fact]
    public async Task A_deputys_votes_can_be_cut_to_a_period()
    {
        var answer = await CallAsync("get_deputy_votes", new() { ["rada_id"] = 200, ["from"] = "2021-09-23", ["to"] = "2021-09-23" });

        Assert.All(answer.Json.GetProperty("rows").EnumerateArray(), r => Assert.StartsWith("2021-09-23", r[1].GetString(), StringComparison.Ordinal));
        Assert.True(answer.Json.GetProperty("total").GetInt32() > 0);
    }

    [Fact]
    public async Task Speech_search_returns_the_matching_paragraphs_verbatim()
    {
        var answer = await CallAsync("search_speeches", new() { ["bill"] = "5599", ["query"] = "олігарх" });

        var paragraphs = answer.Json.GetProperty("speeches").EnumerateArray().SelectMany(s => s.GetProperty("paragraphs").EnumerateArray()).ToList();
        Assert.NotEmpty(paragraphs);
        Assert.All(paragraphs, p => Assert.Contains("олігарх", p[1].GetString(), StringComparison.OrdinalIgnoreCase));
        var stored = await SegmentTextsAsync([.. paragraphs.Select(p => p[0].GetString()!)]);
        Assert.All(paragraphs, p => Assert.Equal(stored[p[0].GetString()!], p[1].GetString()));
    }

    [Fact]
    public async Task Speech_search_by_speaker_keeps_only_that_speakers_speeches()
    {
        var answer = await CallAsync("search_speeches", new() { ["bill"] = "5599", ["speaker_rada_id"] = 285, ["stage"] = "R2" });

        var speeches = answer.Json.GetProperty("speeches").EnumerateArray().ToList();
        Assert.NotEmpty(speeches);
        Assert.All(speeches, s => Assert.Equal(285, s.GetProperty("rada_id").GetInt32()));
        Assert.All(speeches, s => Assert.Equal("R2", s.GetProperty("stage").GetString()));
    }

    [Fact]
    public async Task A_speech_in_full_has_every_paragraph_of_the_transcript()
    {
        var stage = (await StoredBillAsync("5599")).Stages.Single(s => s.Stage == "R1" && s.Number == "5599");
        var speech = stage.Speeches.OrderByDescending(s => s.Words).First();

        var answer = await CallAsync("get_speech", new() { ["speech_id"] = speech.SpeechId });

        Assert.Equal(speech.SegmentIds, answer.Json.GetProperty("paragraphs").EnumerateArray().Select(p => p[0].GetString()));
        Assert.Equal(speech.Speaker.Name, answer.Json.GetProperty("speech").GetProperty("speaker").GetString());
    }

    [Fact]
    public async Task An_unknown_speech_is_not_found()
    {
        var answer = await CallAsync("get_speech", new() { ["speech_id"] = "nothing" });

        Assert.Equal("not_found", answer.Json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Coverage_counts_what_the_database_holds_and_says_the_conclusions_are_not_served()
    {
        var answer = await CallAsync("get_coverage", []);

        await using var command = fixture.Database.CreateCommand("SELECT count(*)::int FROM bill_pages");
        Assert.Equal((int)(await command.ExecuteScalarAsync())!, answer.Json.GetProperty("counts").GetProperty("bill_families").GetInt32());
        Assert.False(answer.Json.GetProperty("model_conclusions").GetProperty("served").GetBoolean());
        Assert.Equal("2021-07-01", answer.Json.GetProperty("transcripts")[0].GetString());
        Assert.Equal("2021-09-23", answer.Json.GetProperty("transcripts")[1].GetString());
    }

    [Fact]
    public async Task The_model_conclusions_come_only_from_their_own_tool_with_the_warning()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.ServerWithConclusions);

        var answer = ToolAnswer.Of(await client.CallToolAsync("get_model_conclusions", new Dictionary<string, object?> { ["bill"] = "5599" }));
        var coverage = ToolAnswer.Of(await client.CallToolAsync("get_coverage", new Dictionary<string, object?>()));

        Assert.False(answer.IsError, answer.Text);
        Assert.StartsWith("MODEL CONCLUSIONS, NOT FACTS", answer.Json.GetProperty("warning").GetString(), StringComparison.Ordinal);
        Assert.Equal("speech_llm", answer.Json.GetProperty("source").GetString());
        Assert.True(answer.Json.GetProperty("speeches_read").GetInt32() > 0);
        Assert.True(coverage.Json.GetProperty("model_conclusions").GetProperty("served").GetBoolean());
    }

    [Fact]
    public async Task No_fact_answer_carries_a_conclusion_of_the_model()
    {
        foreach (var (tool, arguments) in new (string, Dictionary<string, object?>)[]
        {
            ("get_bill", new() { ["number"] = "5599" }),
            ("get_debate", new() { ["number"] = "5599", ["stage"] = "R2" }),
            ("search_speeches", new() { ["bill"] = "5599", ["query"] = "олігарх" }),
        })
        {
            var answer = await CallAsync(tool, arguments);
            Assert.DoesNotContain("speech_llm", answer.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("\"stance\"", answer.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Check_answer_passes_the_datas_own_quote_and_numbers_and_names_each_slip()
    {
        var (segmentId, text) = await LongSegmentAsync();
        var quote = string.Join(' ', text.Split(' ')[1..9]);
        var vote = (await CallAsync("get_vote", new() { ["vote_event_id"] = 15540 })).Json;
        var total = vote.GetProperty("vote").GetProperty("result").EnumerateArray().Select(n => n.GetInt32()).ToArray();
        var servant = vote.GetProperty("by_faction").GetProperty("Слуга народу").GetProperty("result")[0].GetInt32();
        var buimister = VoteChoice.Name((await RollCallAsync(15540)).Single(r => r.RadaId == 200).Choice);

        var answer = await CallAsync("check_answer", new()
        {
            ["quotes"] = new object[]
            {
                new Dictionary<string, object?> { ["segment_id"] = segmentId, ["text"] = $"«{quote}»" },
                new Dictionary<string, object?> { ["segment_id"] = segmentId, ["text"] = quote + " і ще слова, яких не було" },
            },
            ["votes"] = new object[]
            {
                new Dictionary<string, object?> { ["vote_event_id"] = 15540, ["for"] = total[0], ["against"] = total[1] },
                new Dictionary<string, object?> { ["vote_event_id"] = 15540, ["faction"] = "«Слуга народу»", ["for"] = servant - 1 },
                new Dictionary<string, object?> { ["vote_event_id"] = 15540, ["rada_id"] = 200, ["choice"] = buimister },
                new Dictionary<string, object?> { ["vote_event_id"] = 999_999, ["for"] = 1 },
            },
        });

        Assert.False(answer.IsError, answer.Text);
        Assert.False(answer.Json.GetProperty("all_match").GetBoolean());
        Assert.Equal(3, answer.Json.GetProperty("problems").GetInt32());
        Assert.Equal(["verbatim", "not_verbatim"], answer.Json.GetProperty("quotes").EnumerateArray().Select(q => q.GetProperty("verdict").GetString()));
        var votes = answer.Json.GetProperty("votes").EnumerateArray().ToList();
        Assert.Equal(["match", "mismatch", "match", "vote_not_found"], votes.Select(v => v.GetProperty("verdict").GetString()));
        Assert.Equal(servant, votes[1].GetProperty("result")[0].GetInt32());
        Assert.Equal(McpTerms.Contract, answer.Json.GetProperty("data").GetProperty("contract").GetInt32());
    }

    [Fact]
    public async Task Check_answer_finds_a_quote_in_another_paragraph_of_the_same_speech()
    {
        var (segmentId, text) = await LongSegmentAsync();
        var other = await OtherParagraphAsync(segmentId);

        var answer = await CallAsync("check_answer", new()
        {
            ["quotes"] = new object[] { new Dictionary<string, object?> { ["segment_id"] = other, ["text"] = string.Join(' ', text.Split(' ')[..6]) } },
        });

        var verdict = answer.Json.GetProperty("quotes")[0];
        Assert.Equal("verbatim_in_another_paragraph", verdict.GetProperty("verdict").GetString());
        Assert.Equal(segmentId, verdict.GetProperty("segment_id_found").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"votes":[{"vote_event_id":15540,"rada_id":200,"choice":"maybe"}]}""")]
    [InlineData("""{"quotes":[{"segment_id":"x","text":""}]}""")]
    public async Task Check_answer_with_nothing_to_check_or_a_bad_item_is_answered_with_a_hint(string arguments)
    {
        var answer = await CallAsync("check_answer", JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments)!);

        Assert.True(answer.IsError);
        Assert.Equal("invalid_argument", answer.Json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Every_answer_states_the_contract_the_plugin_is_written_for()
    {
        var answer = await CallAsync("get_bill", new() { ["number"] = "5599" });

        Assert.Equal(McpTerms.Contract, answer.Json.GetProperty("data").GetProperty("contract").GetInt32());
    }

    [Fact]
    public async Task The_same_call_gives_the_same_bytes()
    {
        var first = await CallAsync("get_debate", new() { ["number"] = "5599", ["stage"] = "R2" });
        var second = await CallAsync("get_debate", new() { ["number"] = "5599", ["stage"] = "R2" });

        Assert.Equal(first.Text, second.Text);
    }

    private async Task<ToolAnswer> CallAsync(string tool, Dictionary<string, object?> arguments) =>
        ToolAnswer.Of(await _client.CallToolAsync(tool, arguments));

    private static IEnumerable<string?> Ids(ToolAnswer answer, string list, string id) =>
        answer.Json.GetProperty(list).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty(id).ValueKind == JsonValueKind.Number
            ? r.GetProperty(id).GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)
            : r.GetProperty(id).GetString());

    private async Task<BillPage> StoredBillAsync(string number) =>
        JsonSerializer.Deserialize((await new PagesStore(fixture.Database.Contexts()).GetBillPageAsync(number, CancellationToken.None))!.Json, PagesJson.Compact.BillPage)!;

    private async Task<IReadOnlyList<RollCallEntry>> RollCallAsync(int voteEventId) =>
        (await new McpStore(fixture.Database.Contexts()).GetVoteAsync(voteEventId, CancellationToken.None))!.RollCall;

    /// <summary>A paragraph of the second reading of 5599 long enough to quote from, in a speech of several paragraphs.</summary>
    private async Task<(string SegmentId, string Text)> LongSegmentAsync()
    {
        await using var command = fixture.Database.CreateCommand("""
            SELECT g.segment_id, g.text FROM segments g
            WHERE g.segment_id LIKE 'ParlaMint-UA_2021-09-23%' AND length(g.text) > 300
              AND (SELECT count(*) FROM segments o WHERE o.utterance_id = g.utterance_id) > 1
            ORDER BY g.segment_id LIMIT 1
            """);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetString(1));
    }

    private async Task<string> OtherParagraphAsync(string segmentId)
    {
        await using var command = fixture.Database.CreateCommand("""
            SELECT o.segment_id FROM segments g JOIN segments o ON o.utterance_id = g.utterance_id AND o.segment_id <> g.segment_id
            WHERE g.segment_id = $1 ORDER BY o.ord LIMIT 1
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = segmentId });
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<Dictionary<string, string>> SegmentTextsAsync(string[] segmentIds)
    {
        await using var command = fixture.Database.CreateCommand("SELECT segment_id, text FROM segments WHERE segment_id = ANY($1)");
        command.Parameters.Add(new NpgsqlParameter { Value = segmentIds });
        await using var reader = await command.ExecuteReaderAsync();
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            texts[reader.GetString(0)] = reader.GetString(1);
        }

        return texts;
    }
}
