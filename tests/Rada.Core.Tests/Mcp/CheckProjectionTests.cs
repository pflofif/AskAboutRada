using Rada.Core.Mcp;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using static Rada.Core.Tests.Mcp.McpPages;

namespace Rada.Core.Tests.Mcp;

public sealed class CheckProjectionTests
{
    private const string Close = "з питань національної безпеки, оборони і розвідки визначив 13 зумовлюючих, вирішальних поправок";

    private static readonly IReadOnlyList<ParagraphText> Speech =
    [
        new("u50.p1", "Комітет Верховної Ради з питань національної безпеки, оборони та розвідки визначив 13 зумовлюючих, вирішальних поправок.", []),
        new("u50.p2", "Суть цієї поправки полягає в тому, що в назві статті закону словосполучник \"або\" замінити \"та\", тобто поєднати два впливи.", []),
    ];

    private static readonly VoteFacts Whole = new(
        15540, new DateTime(2021, 9, 23, 13, 50, 0), "Поіменне голосування про проект Закону (№5599) - у другому читанні та в цілому", "whole", 1, null,
        [279, 54, 27, 19, 43], true, null, "5599", "5599", "R2", null,
        [new FactionTally(1, 229, 1, 0, 4, 10), new FactionTally(5, 11, 5, 1, 1, 2), new FactionTally(0, 6, 5, 1, 0, 8)],
        [new RollCallEntry(200, "Буймістер Людмила Анатоліївна", 1, 1, VoteChoice.Against), new RollCallEntry(285, "Веніславський Федір Володимирович", 1, 1, VoteChoice.For)],
        new Dictionary<int, string> { [0] = "Позафракційні", [1] = "Слуга народу", [5] = "Голос" });

    private static QuoteVerdict Quote(string segmentId, string text) => CheckProjection.Quote(new QuoteClaim(segmentId, text), Speech);

    [Fact]
    public void A_quote_verbatim_in_the_cited_paragraph_passes() =>
        Assert.Equal("verbatim", Quote("u50.p1", "визначив 13 зумовлюючих, вирішальних поправок").Verdict);

    [Fact]
    public void Case_quotation_marks_and_edge_punctuation_do_not_count() =>
        Assert.Equal("verbatim", Quote("u50.p2", "словосполучник «або» замінити «та»,").Verdict);

    [Fact]
    public void Words_left_out_with_an_ellipsis_must_still_come_in_the_transcripts_order()
    {
        Assert.Equal("verbatim", Quote("u50.p1", "Комітет Верховної Ради … визначив 13 зумовлюючих").Verdict);
        Assert.Equal("verbatim", Quote("u50.p1", "Комітет Верховної Ради (...) визначив 13").Verdict);
        Assert.Equal("not_verbatim", Quote("u50.p1", "визначив 13 … Комітет Верховної Ради").Verdict);
    }

    [Fact]
    public void A_quote_from_another_paragraph_of_the_speech_names_the_paragraph_to_cite()
    {
        var verdict = Quote("u50.p1", "Суть цієї поправки полягає в тому");

        Assert.Equal("verbatim_in_another_paragraph", verdict.Verdict);
        Assert.Equal("u50.p2", verdict.SegmentIdFound);
    }

    [Fact]
    public void A_word_cut_short_or_inflected_otherwise_is_not_verbatim()
    {
        Assert.Equal("not_verbatim", Quote("u50.p1", "вирішальних поправ").Verdict);
        Assert.Equal("not_verbatim", Quote("u50.p2", "впливів").Verdict);
    }

    [Fact]
    public void A_close_quote_comes_back_with_the_transcripts_own_words()
    {
        var verdict = Quote("u50.p1", Close);

        Assert.Equal("not_verbatim", verdict.Verdict);
        Assert.Equal("з питань національної безпеки, оборони та розвідки визначив 13 зумовлюючих, вирішальних поправок", verdict.Transcript);
    }

    [Fact]
    public void An_unknown_paragraph_and_an_empty_quote_are_said_as_such()
    {
        Assert.Equal("paragraph_not_found", CheckProjection.Quote(new QuoteClaim("u99.p1", "будь-що"), null).Verdict);
        Assert.Equal("empty", Quote("u50.p1", " … ").Verdict);
    }

    [Fact]
    public void Totals_as_the_data_has_them_match() =>
        Assert.Equal("match", CheckProjection.Vote(new VoteClaim(15540, For: 279, Against: 54, Abstain: 27), Whole).Verdict);

    [Fact]
    public void A_wrong_number_is_named_and_the_datas_numbers_come_back()
    {
        var verdict = CheckProjection.Vote(new VoteClaim(15540, For: 269, Against: 54, Abstain: 53), Whole);

        Assert.Equal("mismatch", verdict.Verdict);
        Assert.Equal(["for", "abstain"], verdict.Wrong);
        Assert.Equal([279, 54, 27, 19, 43], verdict.Result);
    }

    [Theory]
    [InlineData("«Слуга народу»", 229, null, "Слуга народу")]
    [InlineData("фракція \"СЛУГА НАРОДУ\"", 229, null, "Слуга народу")]
    [InlineData("Голос", null, 5, "Голос")]
    public void A_faction_is_found_by_its_name_or_a_part_of_it(string faction, int? votesFor, int? against, string name)
    {
        var verdict = CheckProjection.Vote(new VoteClaim(15540, faction, For: votesFor, Against: against), Whole);

        Assert.Equal("match", verdict.Verdict);
        Assert.Equal(name, verdict.Faction);
    }

    [Fact]
    public void A_faction_not_in_the_vote_lists_the_factions_that_are()
    {
        var verdict = CheckProjection.Vote(new VoteClaim(15540, "Батьківщина", For: 0), Whole);

        Assert.Equal("faction_not_found", verdict.Verdict);
        Assert.Equal(["Слуга народу", "Голос", "Позафракційні"], verdict.Factions);
    }

    [Fact]
    public void A_deputys_choice_is_checked_against_the_roll_call()
    {
        Assert.Equal("match", CheckProjection.Vote(new VoteClaim(15540, RadaId: 200, Choice: "Against"), Whole).Verdict);

        var wrong = CheckProjection.Vote(new VoteClaim(15540, RadaId: 285, Choice: "not voting"), Whole);
        Assert.Equal("mismatch", wrong.Verdict);
        Assert.Equal("for", wrong.Choice);

        Assert.Equal("not_in_roll_call", CheckProjection.Vote(new VoteClaim(15540, RadaId: 362, Choice: "for"), Whole).Verdict);
    }

    [Fact]
    public void A_vote_the_data_does_not_have_and_a_claim_without_numbers_are_said_as_such()
    {
        Assert.Equal("vote_not_found", CheckProjection.Vote(new VoteClaim(1), null).Verdict);
        Assert.Equal("nothing_to_check", CheckProjection.Vote(new VoteClaim(15540), Whole).Verdict);
    }

    [Fact]
    public void The_check_counts_what_to_fix_and_stamps_the_contract()
    {
        var speeches = new Dictionary<string, IReadOnlyList<ParagraphText>> { ["u50.p1"] = Speech, ["u50.p2"] = Speech };
        var votes = new Dictionary<int, VoteFacts> { [15540] = Whole };

        var clean = CheckProjection.Check([new QuoteClaim("u50.p1", "визначив 13")], [new VoteClaim(15540, For: 279)], speeches, votes, Data);
        var slip = CheckProjection.Check([new QuoteClaim("u50.p1", "визначив 13")], [new VoteClaim(15540, For: 279), new VoteClaim(15540, For: 270)], speeches, votes, Data);

        Assert.True(clean.AllMatch);
        Assert.Equal(2, clean.Checked);
        Assert.Equal(McpTerms.Contract, clean.Data.Contract);
        Assert.False(slip.AllMatch);
        Assert.Equal(1, slip.Problems);
        Assert.StartsWith("Fix every item", slip.Next, StringComparison.Ordinal);
    }

    [Fact]
    public void The_largest_check_stays_within_the_answer_budget()
    {
        // Every quote close enough to come back with the transcript's words (one word of 35 differs), every faction unknown.
        const string Sentence = "Шановні колеги, законопроект про олігархів не працює. ";
        var paragraph = new ParagraphText("ParlaMint-UA_2021-09-23-m0.u150.p17", string.Concat(Enumerable.Repeat(Sentence, 6)), []);
        var said = string.Concat(Enumerable.Repeat(Sentence, 5)).TrimEnd();
        var quote = said[..said.LastIndexOf("працює", StringComparison.Ordinal)] + "діє.";
        var speeches = new Dictionary<string, IReadOnlyList<ParagraphText>> { [paragraph.SegmentId] = [paragraph] };
        var votes = new Dictionary<int, VoteFacts> { [15540] = Whole };

        var answer = CheckProjection.Check(
            [.. Enumerable.Repeat(new QuoteClaim(paragraph.SegmentId, quote), CheckProjection.MaxQuotes)],
            [.. Enumerable.Repeat(new VoteClaim(15540, "Опозиційна платформа-за життя", For: 1), CheckProjection.MaxVotes)],
            speeches, votes, Data);

        Assert.All(answer.Quotes, q => Assert.NotNull(q.Transcript));
        Assert.All(answer.Votes, v => Assert.Equal("faction_not_found", v.Verdict));
        Assert.InRange(McpBudget.Bytes(answer, McpJson.Answers.CheckAnswer), 10_000, McpBudget.MaxBytes);
    }
}
