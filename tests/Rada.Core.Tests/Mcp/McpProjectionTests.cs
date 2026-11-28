using Rada.Core.Mcp;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using static Rada.Core.Tests.Mcp.McpPages;

namespace Rada.Core.Tests.Mcp;

public sealed class McpProjectionTests
{
    [Fact]
    public void The_bill_overview_lists_every_debate_with_only_its_deciding_votes()
    {
        var page = Bill([Stage(1, "R2", [Vote(10, "amendment", 0), Vote(11, "whole", 1)], [Speech(0, Deputy(285, 1))]),
            Stage(2, "CANCEL", [Vote(12, "cancel_resolution", -1)], [], "5599-П")]);

        var answer = BillProjection.Bill(page, Data);

        Assert.Equal([2, 1], answer.Debates.Rows.Select(d => d.Votes));
        Assert.Equal([11], answer.Debates.Rows[0].DecidingVotes!.Select(v => v.VoteEventId));
        Assert.Equal("against the bill", answer.Debates.Rows[1].DecidingVotes![0].ForMeans);
        Assert.Equal("Президент України", answer.Bill.Initiator);
        Assert.Equal("1.0.0+77e5ee5", answer.Data.Version);
    }

    [Fact]
    public void The_bill_overview_says_when_debates_are_later_than_the_transcripts()
    {
        var later = Stage(3, "R1", [Vote(13, "basis", 1)], []) with { Date = new DateOnly(2026, 10, 13) };

        var answer = BillProjection.Bill(Bill([Stage(1, "R2", [], [Speech(0, Deputy(285, 1))]), later]), Data);

        Assert.Contains("1 of 2 debates of this family are later and have votes only", answer.Coverage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_family_too_large_for_one_answer_stays_within_the_budget_and_says_what_it_left_out()
    {
        var members = Enumerable.Range(1, 60).Select(i => Card($"2178-{i}", i % 3 == 0 ? "resolution" : "alternative", new string('т', 300))).ToList();
        var passings = Enumerable.Range(0, 80).Select(i => new PassingStep("5599", new DateOnly(2020, 1, 1).AddDays(i), "Надано для ознайомлення")).ToList();
        var stages = Enumerable.Range(0, 120).Select(i => Stage(i, i % 2 == 0 ? "R2" : "OTHER", i % 2 == 0 ? [Vote(i, "whole", 1)] : [], [])).ToList();

        var answer = BillProjection.Bill(Bill(stages, members, passings), Data);

        Assert.InRange(McpBudget.Bytes(answer, McpJson.Answers.BillAnswer), 1, McpBudget.MaxBytes);
        Assert.Equal(60, answer.RegisterSteps.Omitted);
        Assert.Equal(60, answer.Debates.Omitted);
        Assert.All(answer.Debates.Rows, d => Assert.NotNull(d.DecidingVotes));
    }

    [Theory]
    [InlineData("про скасування рішення Верховної Ради України від 23.09.2021 про прийняття у другому читанні та в цілому проекту Закону про запобігання загрозам",
        "про скасування рішення Верховної Ради України від 23.09.2021 про прийняття у другому читанні та в цілому …")]
    [InlineData("про прийняття за основу проекту Закону України про запобігання загрозам", "про прийняття за основу …")]
    [InlineData("про відхилення проєкту Закону України про чесну політику", "про відхилення …")]
    [InlineData("про звернення до Кабінету Міністрів", "про звернення до Кабінету Міністрів")]
    public void A_resolution_keeps_what_it_is_about_verbatim_and_drops_the_bill_title_it_repeats(string title, string shortTitle) =>
        Assert.Equal(shortTitle, BillProjection.ResolutionTitle(title));

    [Fact]
    public void Every_page_of_a_large_debate_is_within_the_budget_and_shows_each_row_exactly_once()
    {
        var votes = Enumerable.Range(1, 300).Select(i => Vote(i, i % 10 == 0 ? "whole" : "amendment", i % 10 == 0 ? 1 : 0)).ToList();
        var speeches = Enumerable.Range(0, 160).Select(i => Speech(i, Deputy(200 + (i % 50), 1))).ToList();
        var stage = Stage(1, "R2", votes, speeches);
        var page = Bill([stage]);

        var (seenVotes, seenSpeeches, pages) = (new List<int>(), new List<string>(), 0);
        int[]? offsets = [0, 0];
        while (offsets is not null)
        {
            var answer = BillProjection.Debate(page, stage, Data, offsets[0], offsets[1]);
            Assert.InRange(McpBudget.Bytes(answer, McpJson.Answers.DebateAnswer), 1, McpBudget.MaxBytes);
            seenSpeeches.AddRange(answer.Speeches!.Rows.Select(s => s.SpeechId));
            seenVotes.AddRange(answer.Votes!.Rows.Select(v => v.VoteEventId));
            offsets = answer.NextCursor is null ? null : McpCursor.Parse(answer.NextCursor, 2);
            pages++;
        }

        Assert.Equal(speeches.Select(s => s.SpeechId), seenSpeeches);
        Assert.Equal(votes.Select(v => v.VoteEventId), seenVotes);
        Assert.InRange(pages, 7, 20);
    }

    [Fact]
    public void Deciding_votes_of_a_debate_carry_their_faction_breakdown_and_amendments_do_not()
    {
        var stage = Stage(1, "R2", [Vote(10, "amendment", 0), Vote(11, "whole", 1)], []);

        var votes = BillProjection.Debate(Bill([stage]), stage, Data, 0, 0).Votes!.Rows;

        Assert.Null(votes[0].ByFaction);
        Assert.Equal(10, votes[0].AmendmentNo);
        Assert.Equal([229, 1, 0, 4, 10], votes[1].ByFaction!["Слуга народу"]);
        Assert.Equal([6, 5, 1, 0, 8], votes[1].ByFaction!["Позафракційні"]);
    }

    [Fact]
    public void A_speaker_without_a_faction_at_the_time_says_why()
    {
        var stage = Stage(1, "R1", [], [Speech(0, Deputy(221, null, "Малюська Денис Леонтійович")), Speech(1, Guest()), Speech(2, Deputy(285, 1))]);

        var rows = BillProjection.Debate(Bill([stage]), stage, Data, 0, 0).Speeches!.Rows;

        Assert.Equal(("not a deputy on the date", (bool?)null), (rows[0].Note, rows[0].Guest));
        Assert.Equal(((string?)null, (bool?)true), (rows[1].Note, rows[1].Guest));
        Assert.Equal("Слуга народу", rows[2].Faction);
        Assert.Equal("seg2", rows[2].ExcerptSegmentId);
        Assert.Equal("for", rows[2].OwnVotes!["15540"]);
    }

    [Fact]
    public void Several_debates_matching_a_number_are_listed_to_choose_from()
    {
        var page = Bill([Stage(1, "R1", [], []), Stage(2, "R2", [], []), Stage(3, "CANCEL", [], [], "5599-П")]);

        Assert.Equal(2, BillProjection.Matching(page, "5599", null, null).Count);
        Assert.Equal([2L], BillProjection.Matching(page, "5599", "R2", null).Select(s => s.QuestionId));
        Assert.Equal([3L], BillProjection.Matching(page, "5599-п", null, null).Select(s => s.QuestionId));
    }

    [Fact]
    public void A_vote_lists_who_voted_otherwise_than_their_faction_majority_by_the_rule()
    {
        var vote = RollCallVote();

        var answer = VoteProjection.Vote(vote, Data, everyDeputy: false, faction: null, from: 0);

        Assert.Equal([["Буймістер Людмила Анатоліївна", 200, "Слуга народу", "against"], ["Юнаков Іван Сергійович", 263, "Слуга народу", "not_voting"]],
            answer.AgainstFactionMajority.Rows);
        Assert.Equal("for", answer.ByFaction["Слуга народу"].Majority);
        Assert.Null(answer.ByFaction["Позафракційні"].Majority);
        Assert.Contains("differs for 1 of 6 deputies", answer.Note, StringComparison.Ordinal);
        Assert.Null(answer.RollCall);
    }

    [Fact]
    public void The_whole_roll_call_can_be_narrowed_to_one_faction()
    {
        var answer = VoteProjection.Vote(RollCallVote(), Data, everyDeputy: true, faction: "голос", from: 0);

        Assert.Equal(["Голос"], answer.RollCall!.Rows.Select(r => r[2]).Distinct());
        Assert.Null(answer.NextCursor);
    }

    [Fact]
    public void A_deputys_vote_is_with_or_against_the_faction_majority_or_not_counted()
    {
        var faction = new Rada.Core.Votes.FactionVoteCounts(231, 1, 0, 1, 11);

        Assert.Equal("against", DeputyProjection.Verdict(new DeputyVoteFacts(14273, DateTime.MinValue, "5599", "5599", "basis", 1, VoteChoice.Against, 1, faction)));
        Assert.Equal("with", DeputyProjection.Verdict(new DeputyVoteFacts(14273, DateTime.MinValue, "5599", "5599", "basis", 1, VoteChoice.For, 1, faction)));
        Assert.Null(DeputyProjection.Verdict(new DeputyVoteFacts(14273, DateTime.MinValue, "5599", "5599", "basis", 1, VoteChoice.Absent, 1, faction)));
    }

    [Fact]
    public void The_votes_against_the_faction_majority_are_summarised_by_year_and_by_bill()
    {
        DeputyVoteFacts Vote(int id, int year, string family) => new(id, new DateTime(year, 3, 1).AddDays(id), family, family, "basis", 1, VoteChoice.Against, 1, null);
        var votes = new[] { Vote(1, 2020, "2178"), Vote(2, 2020, "2178"), Vote(3, 2021, "5599"), Vote(4, 2021, "2178"), Vote(5, 2023, "9419") };

        var summary = DeputyProjection.Summary(votes);

        Assert.Equal(new Dictionary<string, int> { ["2020"] = 2, ["2021"] = 2, ["2023"] = 1 }, summary.ByYear);
        Assert.Equal(["2178", "9419", "5599"], summary.ByBill.Rows.Select(r => (string)r[0]!));
        Assert.Equal(3, summary.ByBill.Rows[0][1]);
        Assert.Equal(3, summary.Bills);
    }

    [Fact]
    public void A_long_speech_is_paged_paragraph_by_paragraph_within_the_budget()
    {
        var paragraphs = Enumerable.Range(0, 120).Select(i => new SpeechParagraph($"seg{i}", "uk", null, new string('л', 900), i == 3 ? ["(Шум у залі)"] : [])).ToList();
        var speech = new SpeechText("id", new DateOnly(2021, 9, 23), 1, "Питання", "5599", "5599", "R2", "discussion", null, 16_639, Deputy(285, 1),
            [new SittingLink("s", "https://www.rada.gov.ua/meeting/stenogr/show/7828.html", Sources.ParlaMint)], paragraphs, McpPages.Factions, Sources.ParlaMint, null);

        var seen = new List<string>();
        int? from = 0;
        while (from is { } f)
        {
            var answer = SpeechProjection.Speech(speech, null, f, Data);
            Assert.InRange(McpBudget.Bytes(answer, McpJson.Answers.SpeechAnswer), 1, McpBudget.MaxBytes);
            seen.AddRange(answer.Paragraphs.Select(p => (string)p[0]));
            from = answer.NextCursor is null ? null : McpCursor.Parse(answer.NextCursor, 1)![0];
        }

        Assert.Equal(paragraphs.Select(p => p.SegmentId), seen);
    }

    [Fact]
    public void Model_conclusions_come_with_the_warning_and_keep_only_the_arguments_asked_for()
    {
        var analysis = new SpeechAnalysisPage("ok", new StancePage("con", "bill", "Вважає закон фарсом.", 3, 3, ["seg0"]),
            [new ArgumentPage("Закон легалізує олігархію.", "con", "seg0", "цей закон це все одно, що легалізувати олігархію", 0, 10, "exact"),
             new ArgumentPage("Закон потрібен.", "pro", "seg0", "закон потрібен", 0, 5, "snapped")],
            new QuoteCounts(1, 1, 0), "ollama:qwen3:8b", "2.0.0", DateTimeOffset.UnixEpoch, Sources.SpeechLlm);
        var stage = Stage(1, "R1", [], [Speech(0, Deputy(362, 3, "Тимошенко Юлія Володимирівна")) with { Analysis = analysis }, Speech(1, Deputy(285, 1))]);

        var answer = ConclusionsProjection.Conclusions(Bill([stage]), null, null, null, "con", new Dictionary<string, object>(), 0, Data);

        Assert.StartsWith("MODEL CONCLUSIONS, NOT FACTS", answer.Warning, StringComparison.Ordinal);
        Assert.Equal(["ollama:qwen3:8b"], answer.Models);
        Assert.Equal(1, answer.SpeechesRead);
        Assert.Equal(["con", "bill", "3/3"], answer.Speeches[0].Stance);
        Assert.Equal(["Закон легалізує олігархію.", "цей закон це все одно, що легалізувати олігархію", "seg0", "con", "exact"], Assert.Single(answer.Speeches[0].Arguments));
        Assert.Equal("speech_llm", answer.Source);
    }

    private static VoteFacts RollCallVote() => new(
        15540, new DateTime(2021, 9, 23, 13, 50, 30), "Поіменне голосування", "whole", 1, null, [279, 54, 27, 19, 43], true, null, "5599", "5599", "R2", null,
        [new FactionTally(1, 3, 1, 0, 1, 0), new FactionTally(5, 0, 0, 0, 0, 1), new FactionTally(0, 1, 0, 0, 0, 0)],
        [
            new RollCallEntry(285, "Веніславський Федір Володимирович", 1, 1, VoteChoice.For),
            new RollCallEntry(200, "Буймістер Людмила Анатоліївна", 1, 1, VoteChoice.Against),
            new RollCallEntry(263, "Юнаков Іван Сергійович", 1, 1, VoteChoice.NotVoting),
            new RollCallEntry(238, "Завітневич Олександр Михайлович", 1, 1, VoteChoice.For),
            new RollCallEntry(248, "Качура Олександр Анатолійович", 1, 0, VoteChoice.For),
            new RollCallEntry(424, "Василенко Леся Володимирівна", 5, 5, VoteChoice.Absent),
        ],
        new Dictionary<int, string> { [0] = "Позафракційні", [1] = "Слуга народу", [5] = "Голос" });
}
