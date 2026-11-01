using Rada.Core.Factions;
using Rada.Core.OpenData;
using Rada.Core.Pages;
using Rada.Core.Votes;

namespace Rada.Core.Tests.Pages;

public class PageBuilderTests
{
    private static readonly DateOnly FirstReading = new(2021, 7, 1);

    private static readonly PageProvenance Provenance = new("test", DateTimeOffset.UnixEpoch, new Dictionary<string, string> { ["rada"] = "r1" }, "mps-trans_fr");

    [Fact]
    public void Bill_page_lists_the_main_bill_first_and_debates_by_date()
    {
        var page = Builder().BuildBill("5599");

        Assert.Equal("Проект Закону про запобігання загрозам", page.Title);
        Assert.Equal("5599", page.Page.Family.MainNumber);
        Assert.Equal(["5599", "5599-1"], page.Page.Family.Members.Select(m => m.Number));
        Assert.Equal(["5599", "5599-1"], page.Numbers);
        Assert.Equal(["R1", "R2"], page.Page.Stages.Select(s => s.Stage));
        Assert.Equal((new DateOnly(2021, 9, 23), 2, 4), (page.LastDate, page.Debates, page.Speeches));
        Assert.Equal("https://www.rada.gov.ua/meeting/stenogr/show/7770.html", Assert.Single(page.Page.Stages[0].Sittings).SourceUrl);
        Assert.Equal(["Одержано", "Прийнято в першому читанні"], page.Page.Family.Passings.Select(p => p.Title));
    }

    [Fact]
    public void Speaker_faction_is_the_membership_at_the_time_of_the_speech()
    {
        var speeches = Builder().BuildBill("5599").Page.Stages[0].Speeches;

        var boyko = speeches.Single(s => s.Speaker.PersonId == "Boyko").Speaker;
        Assert.Equal((2, 325), (boyko.FactionCode, boyko.DeputyPage));

        // Малюська's mandate ended in 2019; in 2021 he reported as minister: a roll-call id, no faction.
        var malyuska = speeches.Single(s => s.Speaker.PersonId == "Malyuska").Speaker;
        Assert.Equal([221], malyuska.RadaIds);
        Assert.Null(malyuska.FactionCode);

        var guest = speeches.Single(s => s.Speaker.PersonId == "Guest").Speaker;
        Assert.Empty(guest.RadaIds);
        Assert.Null(guest.DeputyPage);
    }

    [Fact]
    public void Votes_carry_tallies_by_faction_and_the_page_lists_the_factions_it_mentions()
    {
        var page = Builder().BuildBill("5599").Page;

        var basis = page.Stages[0].Votes.Single(v => v.VoteEventId == 14273);
        Assert.Equal([1, 2], basis.ByFaction.Select(f => f.FactionCode));
        Assert.Equal((230, 0), (basis.ByFaction[0].For, basis.ByFaction[0].Against));
        Assert.Equal([14271, 14273], page.Stages[0].Votes.Select(v => v.VoteEventId));
        Assert.Equal(["Слуга народу", "Опозиційна платформа-за життя"], page.Factions.Select(f => f.ShortName));
    }

    [Fact]
    public void Speech_shows_own_votes_alignment_and_a_verbatim_excerpt()
    {
        var paragraph = "Шановні колеги, " + string.Concat(Enumerable.Repeat("цей законопроект не про олігархів. ", 10));
        var boyko = Builder(paragraph).BuildBill("5599").Page.Stages[0].Speeches.Single(s => s.Speaker.PersonId == "Boyko");

        Assert.Equal([new OwnVote(14273, "against", Sources.Vote)], boyko.OwnVotes);
        Assert.Equal("fill", boyko.Alignment);
        Assert.EndsWith("…", boyko.Excerpt, StringComparison.Ordinal);
        Assert.StartsWith(boyko.Excerpt[..^1], paragraph, StringComparison.Ordinal);
        Assert.InRange(boyko.Excerpt.Length, 200, PageBuilder.ExcerptLength + 1);
    }

    [Fact]
    public void Family_missing_from_the_bills_register_takes_the_agenda_title()
    {
        var page = Builder().BuildBill("13338");

        Assert.Null(page.Page.Family.MainNumber);
        Assert.Empty(page.Page.Family.Members);
        Assert.Equal("Проект Постанови про зміни у складі комісії", page.Title);
    }

    [Theory]
    [InlineData("Коротко.", 240, "Коротко.")]
    [InlineData("Перше друге, третє четверте", 15, "Перше друге…")]
    [InlineData("Довжелезнеслово", 5, "Довже…")]
    public void Excerpt_is_cut_at_a_word_boundary(string paragraph, int length, string expected) =>
        Assert.Equal(expected, PageBuilder.Excerpt(paragraph, length));

    [Fact]
    public void Deputy_who_changed_surname_has_one_page_under_the_newest_id()
    {
        var builder = Builder();
        var group = builder.DeputyGroups.Single(g => g.Any(d => d.RadaId == 134));

        var page = builder.BuildDeputy(group, EmptyVotes);

        Assert.Equal((450, "Скрипка Тетяна Василівна"), (page.RadaId, page.FullName));
        Assert.Equal([450, 134], page.RadaIds);
        Assert.Equal(["Рябуха Тетяна Василівна"], page.Page.OtherNames);
        Assert.Equal([1, 0, 1], page.Page.FactionHistory.Select(f => f.FactionCode));
    }

    [Fact]
    public void Deputy_page_lists_speeches_on_bills_newest_first_with_own_votes()
    {
        var builder = Builder();

        var page = builder.BuildDeputy(builder.DeputyGroups.Single(g => g[0].RadaId == 325), EmptyVotes);

        Assert.Equal(("Boyko", 2), (page.PersonId, page.Speeches));
        var bill = Assert.Single(page.Page.Bills);
        Assert.Equal(("5599", "Проект Закону про запобігання загрозам"), (bill.FamilyKey, bill.Title));
        Assert.Equal([new DateOnly(2021, 9, 23), FirstReading], bill.Speeches.Select(s => s.Date));
        Assert.Equal("against", Assert.Single(bill.Speeches[1].OwnVotes).Choice);
    }

    [Fact]
    public void Speech_carries_the_model_analysis_with_only_the_verified_quotes()
    {
        var speeches = Builder().BuildBill("5599").Page.Stages[0].Speeches;

        var analysis = speeches.Single(s => s.SpeechId == "s-boyko").Analysis!;
        Assert.Equal(("ok", Sources.SpeechLlm, "ollama:qwen3:8b", "1.0.0"), (analysis.Status, analysis.Source, analysis.Model, analysis.PromptVersion));
        var stance = analysis.Stance!;
        Assert.Equal(("con", "bill", 2, 3), (stance.Label, stance.Target, stance.AgreementRuns, stance.TotalRuns));
        Assert.Equal(["s-boyko.p1"], stance.EvidenceSegmentIds);
        Assert.Equal(["exact", "snapped"], analysis.Arguments.Select(a => a.Verification));
        Assert.Equal(new QuoteCounts(1, 1, 1), analysis.Quotes);

        var invalid = speeches.Single(s => s.SpeechId == "s-guest").Analysis!;
        Assert.Equal(("invalid", (StancePage?)null, 0), (invalid.Status, invalid.Stance, invalid.Arguments.Count));
        Assert.Null(speeches.Single(s => s.SpeechId == "s-malyuska").Analysis);
    }

    [Fact]
    public void Speech_pages_get_the_analyses_the_bill_pages_show()
    {
        var builder = Builder();

        var analyses = builder.SpeechAnalyses().ToList();

        Assert.Equal(["s-boyko", "s-guest"], analyses.Select(a => a.SpeechId).Order(StringComparer.Ordinal));
        Assert.Equal(builder.BuildBill("5599").Page.Stages[0].Speeches.Single(s => s.SpeechId == "s-boyko").Analysis!.Stance!.Label,
            analyses.Single(a => a.SpeechId == "s-boyko").Page.Stance!.Label);
    }

    private static readonly DeputyVotes EmptyVotes = new([], new FactionAgreement(new Ratio(0, 0), new Ratio(0, 0), FactionMajority.Rule), [], Sources.Vote);

    private static PageBuilder Builder(string excerptSource = "Шановні колеги!") => new(new PageSources(
        Bills:
        [
            new BillRow(72232, "5599-1", "5599", "alternative", "Проект Закону", "про деолігархізацію", new DateOnly(2021, 6, 15), "Народний депутат України", null, null, null, null),
            new BillRow(72105, "5599", "5599", "main", "Проект Закону", "про запобігання загрозам", new DateOnly(2021, 6, 2), "Президент України", "Безпека і оборона",
                "Закон підписано", new DateOnly(2021, 11, 8), "http://w1.c1.rada.gov.ua/pls/zweb2/webproc4_1?pf3511=72105"),
        ],
        Passings:
        [
            new PassingRow(72105, 2, FirstReading, "Прийнято в першому читанні"),
            new PassingRow(72105, 1, new DateOnly(2021, 6, 2), "Одержано"),
        ],
        Debates:
        [
            new DebateRow(202109232, new DateOnly(2021, 9, 23), "5599", "5599", "R2", "Проект Закону про запобігання загрозам (друге читання)"),
            new DebateRow(20210701183, FirstReading, "5599", "5599", "R1", "Проект Закону про запобігання загрозам"),
            new DebateRow(202510231, new DateOnly(2025, 10, 23), "13338", "13338", "ADOPTION", "Проект Постанови про зміни у складі комісії"),
        ],
        Sittings: [new SittingRow(20210701183, FirstReading, "ParlaMint-UA_2021-07-01-m1", "https://www.rada.gov.ua/meeting/stenogr/show/7770.html")],
        Votes:
        [
            Vote(14273, 20210701183, FirstReading, "15:40", "basis", 1),
            Vote(14271, 20210701183, FirstReading, "12:10", "include_in_agenda", 0),
        ],
        Tallies:
        [
            new TallyRow(14273, 2, new FactionVoteCounts(0, 37, 0, 1, 6)),
            new TallyRow(14273, 1, new FactionVoteCounts(230, 0, 2, 4, 9)),
        ],
        Speeches:
        [
            Speech("s-boyko", 20210701183, FirstReading, "Boyko", "Бойко Юрій Анатолійович", 30, "discussion", allDirect: false, excerptSource),
            Speech("s-malyuska", 20210701183, FirstReading, "Malyuska", "Малюська Денис Леонтійович", 10, "report", allDirect: true, "Дякую."),
            Speech("s-guest", 20210701183, FirstReading, "Guest", "Гість Іван Іванович", 20, "discussion", allDirect: true, "Добрий день."),
            Speech("s-boyko-r2", 202109232, new DateOnly(2021, 9, 23), "Boyko", "Бойко Юрій Анатолійович", 5, "amendment", allDirect: true, "Поправка."),
        ],
        OwnVotes: [new OwnVoteRow("s-boyko", 14273, VoteChoice.Against)],
        PersonLinks:
        [
            new PersonLinkRow("Boyko", 325, "photo+name_birth"),
            new PersonLinkRow("Malyuska", 221, "photo+name_birth"),
            new PersonLinkRow("Ryabukha", 134, "photo+name_birth"),
            new PersonLinkRow("Ryabukha", 450, "photo+name_birth"),
        ],
        Deputies:
        [
            new DeputyInfo(325, "Бойко Юрій Анатолійович", 11094, new DateOnly(2019, 8, 29), null, "http://itd.rada.gov.ua/mps/info/page/11094"),
            new DeputyInfo(221, "Малюська Денис Леонтійович", 21000, new DateOnly(2019, 8, 29), new DateOnly(2019, 8, 29), null),
            new DeputyInfo(134, "Рябуха Тетяна Василівна", 21214, new DateOnly(2019, 8, 29), null, null),
            new DeputyInfo(450, "Скрипка Тетяна Василівна", 21214, new DateOnly(2019, 8, 29), null, null),
        ],
        Memberships:
        [
            new FactionMembership(325, 2, At("2019-08-29T13:49"), At("2022-04-14T10:00")),
            new FactionMembership(325, 9, At("2022-04-21T12:00"), null),
            new FactionMembership(221, 1, At("2019-08-29T13:00"), null),
            new FactionMembership(134, 1, At("2019-08-29T14:16"), null),
            new FactionMembership(450, 0, At("2021-09-27T15:14"), At("2021-10-05T09:00")),
            new FactionMembership(450, 1, At("2021-10-05T09:00"), null),
        ],
        Factions:
        [
            new Faction(0, "Позафракційні", FactionKind.None),
            new Faction(1, "Фракція політичної партії \"СЛУГА НАРОДУ\"", FactionKind.Faction),
            new Faction(2, "Фракція політичної партії \"ОПОЗИЦІЙНА ПЛАТФОРМА-ЗА ЖИТТЯ\"", FactionKind.Faction),
            new Faction(9, "Депутатська група \"Платформа за життя та мир\" у Верховній Раді України", FactionKind.Group),
        ],
        Analyses:
        [
            // p7 is not a paragraph of the speech: it is left out of the evidence.
            new SpeechAnalysisRow("s-boyko", "ok", "con", "bill", "Закликає не підтримувати.", 2, 3, ["p1", "p7"], "ollama:qwen3:8b", "1.0.0",
                DateTimeOffset.UnixEpoch,
            [
                new AnalysisArgumentRow("Закон вибірковий.", "con", "s-boyko.p1", "цей законопроект", 16, 32, "exact"),
                new AnalysisArgumentRow("Закон не про олігархів.", "con", "s-boyko.p1", "не про олігархів", 33, 49, "snapped"),
                new AnalysisArgumentRow("Вигадане.", "con", null, null, null, null, "rejected"),
            ]),
            new SpeechAnalysisRow("s-guest", "invalid", null, null, null, 0, 0, [], "ollama:qwen3:8b", "1.0.0", DateTimeOffset.UnixEpoch, []),
        ],
        Provenance));

    private static VoteRow Vote(int id, long questionId, DateOnly date, string time, string kind, int polarity) => new(
        id, questionId, date, date.ToDateTime(TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture)), $"vote {id}", kind, polarity,
        null, null, 275, 39, 0, 20, 90, true, null, "rule");

    private static SpeechRow Speech(string id, long questionId, DateOnly date, string person, string name, int ord, string type, bool allDirect, string text) => new(
        id, questionId, date, person, name, ord, type, 0, 100, [$"{id}.p1"], date.ToDateTime(new TimeOnly(15, 0)), allDirect, text);

    private static DateTime At(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
