using Rada.Core.Debates;
using Rada.Core.Votes;

namespace Rada.Core.Tests.Debates;

public class DebateBuilderTests
{
    private static readonly DateOnly Day = new(2021, 7, 1);
    private const long Bill = 1;
    private const long Cancel = 2;

    private static readonly Dictionary<long, QuestionInfo> Questions = new()
    {
        [Bill] = new(Bill, "5599", "5599"),
        [Cancel] = new(Cancel, "5599-П3", "5599"),
    };

    private static readonly Dictionary<string, IReadOnlyList<string>> Names = new()
    {
        ["malyuska"] = ["Малюська Денис Леонтійович"],
        ["zavitnevych"] = ["Завітневич Олександр Михайлович"],
        ["nikolaienko"] = ["Ніколаєнко Андрій Іванович"],
        ["ivchenko"] = ["Івченко Вадим Євгенович"],
    };

    private static readonly ReporterInfo[] Reporters =
    [
        // Reporters of a jointly debated group are listed under another question of the family.
        new(99, "5599", new DateOnly(2021, 6, 29), 'D', "МАЛЮСЬКА Денис Леонтійович "),
        new(99, "5599", new DateOnly(2021, 6, 29), 'S', "ЗАВІТНЕВИЧ Олександр Михайлович"),
        // The author of a cancellation resolution three months later is not a reporter of the first reading.
        new(98, "5599", new DateOnly(2021, 10, 19), 'D', "НІКОЛАЄНКО Андрій Іванович"),
    ];

    private static readonly Dictionary<string, IReadOnlyList<string>> NoPassings = [];

    private static DayUtteranceText U(string id, string? person, string role, long? question, params string[] paragraphs) =>
        new(id, person, role, question, [.. paragraphs.Select((p, i) => new SegmentText($"{id}.p{i + 1}", p))]);

    private static string Words(int n) => string.Join(' ', Enumerable.Repeat("слово", n));

    private static readonly DayUtteranceText[] FirstReading =
    [
        U("u1", "chair", "chair", Bill, "Переходимо до розгляду законопроекту 5599."),
        U("u2", "malyuska", "regular", Bill, "Доброго дня, колеги! " + Words(40)),
        U("u3", "chair", "chair", Bill, "Співдоповідь комітету."),
        U("u4", "zavitnevych", "regular", Bill, Words(60)),
        U("u5", "chair", "chair", Bill, "Слово надається від фракції \"Батьківщина\"."),
        U("u6", "nikolaienko", "regular", Bill, Words(80)),
        U("u7", "nikolaienko", "regular", Bill, "Дякую."),
        U("u8", "chair", "chair", Bill, "Ставлю на голосування пропозицію про прийняття за основу проекту Закону.", "За-275", "Рішення прийнято."),
    ];

    private static readonly DayVote[] FirstReadingVotes =
    [
        new(14273, Bill, "Поіменне голосування про проект  Закону про запобігання загрозам (№5599)", "u8.p2", true),
    ];

    [Fact]
    public void Vote_takes_its_stage_from_the_chair_and_the_debate_from_its_votes()
    {
        var day = DebateBuilder.BuildDay(Day, FirstReading, FirstReadingVotes, Questions, Reporters, Names, NoPassings);

        var vote = Assert.Single(day.Votes);
        Assert.Equal((VoteKind.Basis, 1, "5599"), (vote.Meaning.Kind, vote.Meaning.Polarity, vote.TargetNumber));
        Assert.Equal(new Debate(Bill, Day, "5599", "5599", "R1"), Assert.Single(day.Debates));
    }

    [Fact]
    public void Speech_types_follow_reporters_and_the_chairs_words()
    {
        var day = DebateBuilder.BuildDay(Day, FirstReading, FirstReadingVotes, Questions, Reporters, Names, NoPassings);
        var types = day.Speeches.ToDictionary(s => s.PersonId, s => s.Type);

        Assert.Equal("report", types["malyuska"]);
        Assert.Equal("co_report", types["zavitnevych"]);
        Assert.Equal("faction_statement", types["nikolaienko"]);
    }

    [Fact]
    public void Utterances_of_one_person_in_one_debate_form_one_speech()
    {
        var day = DebateBuilder.BuildDay(Day, FirstReading, FirstReadingVotes, Questions, Reporters, Names, NoPassings);

        var speech = day.Speeches.Single(s => s.PersonId == "nikolaienko");
        Assert.Equal(["u6", "u7"], speech.UtteranceIds);
        Assert.Equal(81, speech.Words);
        Assert.Equal($"{Bill}:20210701:nikolaienko:0", speech.SpeechId);
        Assert.DoesNotContain(day.Speeches, s => s.PersonId == "chair");
    }

    [Fact]
    public void Second_reading_speeches_are_split_by_amendment()
    {
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Правка номер 3, Івченко."),
            U("i1", "ivchenko", "regular", Bill, Words(50)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування правку номер 3. Комітет не підтримав.", "За-25"),
            U("c3", "chair", "chair", Bill, "Правка 5, Івченко."),
            U("i2", "ivchenko", "regular", Bill, Words(30)),
            U("c4", "chair", "chair", Bill, "Ставлю на голосування.", "За-31"),
        ];
        DayVote[] votes =
        [
            new(1, Bill, "Поіменне голосування про підтримку поправки №3 до проекту Закону", "c2.p2", false),
            new(2, Bill, "Поіменне голосування про підтримку поправки №5 до проекту Закону", "c4.p2", true),
        ];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal([3, 5], day.Speeches.Select(s => s.AmendmentNo));
        Assert.All(day.Speeches, s => Assert.Equal("amendment", s.Type));
        Assert.Equal("R2", Assert.Single(day.Debates).Stage);
    }

    [Fact]
    public void Reporter_presenting_the_next_amendment_right_after_a_vote_gets_the_next_number()
    {
        // 23.09.2021, 5599: the chair's last words before the reporter name amendment 10, already voted on;
        // the reporter then presents 38, and the chair names it only when putting it to the vote.
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Ставлю на голосування питання про підтримку правки номер 10.", "За-286"),
            U("v1", "venislavskyi", "regular", Bill, "Друга поправка, яку комітет визначив вирішальною, – це правка номер 38. " + Words(40)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування питання про підтримку правки номер 38.", "За-269"),
            U("c3", "chair", "chair", Bill, "Будь ласка, Федір Володимирович."),
            U("v2", "venislavskyi", "regular", Bill, "Наступна правка стосується статті 3, це правка номер 271. " + Words(40)),
            U("c4", "chair", "chair", Bill, "Ставлю на голосування питання про підтримку правки 271.", "За-269"),
        ];
        DayVote[] votes =
        [
            new(1, Bill, "Поіменне голосування про підтримку поправки №10 до проекту Закону", "c1.p2", true),
            new(2, Bill, "Поіменне голосування про підтримку поправки №38 до проекту Закону", "c2.p2", true),
            new(3, Bill, "Поіменне голосування про підтримку поправки №271 до проекту Закону", "c4.p2", true),
        ];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal([38, 271], day.Speeches.Select(s => s.AmendmentNo));
        Assert.All(day.Speeches, s => Assert.Equal("amendment", s.Type));
    }

    [Fact]
    public void Chair_giving_the_floor_by_a_bare_number_after_a_vote_points_to_the_next_amendment()
    {
        // "За-54 Рішення не прийнято. 1464, Василь Іванович": only the amendment just voted on follows the word "поправка".
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Ставлю на голосування поправку 1460. Комітет пропонує відхилити.", "За-54", "Рішення не прийнято. 1464, Василь Іванович."),
            U("n1", "nimchenko", "regular", Bill, Words(60)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування.", "За-60"),
        ];
        DayVote[] votes =
        [
            new(1, Bill, "Поіменне голосування про підтримку поправки №1460 до проекту Закону", "c1.p2", false),
            new(2, Bill, "Поіменне голосування про підтримку поправки №1464 до проекту Закону", "c2.p2", false),
        ];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(1464, Assert.Single(day.Speeches).AmendmentNo);
    }

    [Fact]
    public void Amendment_the_chair_names_before_its_vote_wins_over_one_the_speaker_mentions()
    {
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Правка номер 45, Івченко."),
            U("i1", "ivchenko", "regular", Bill, "Моя правка 45 пов'язана з правкою 30. " + Words(40)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування правку 30.", "За-40", "Ставлю на голосування правку 45.", "За-45"),
        ];
        DayVote[] votes =
        [
            new(1, Bill, "Поіменне голосування про підтримку поправки №30 до проекту Закону", "c2.p2", false),
            new(2, Bill, "Поіменне голосування про підтримку поправки №45 до проекту Закону", "c2.p4", false),
        ];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(45, Assert.Single(day.Speeches).AmendmentNo);
    }

    [Fact]
    public void Amendment_the_chair_names_but_nobody_votes_on_does_not_take_the_speech()
    {
        // "Правка номер 9, Василенко. Не наполягає. 14-а, Умєров": amendments whose authors do not insist get no vote.
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Правка номер 9, Василенко. Не наполягає. 14-а, Умєров. 16-а, Геращенко."),
            U("g1", "ivchenko", "regular", Bill, "Прошу поставити на підтвердження правку номер 15. " + Words(30)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування.", "За-120"),
        ];
        DayVote[] votes = [new(1, Bill, "Поіменне голосування про підтримку поправки №15 до проекту Закону", "c2.p2", false)];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(15, Assert.Single(day.Speeches).AmendmentNo);
    }

    [Fact]
    public void Amendment_the_chair_names_keeps_the_speech_when_its_vote_is_not_anchored()
    {
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Правка номер 45, Івченко."),
            U("i1", "ivchenko", "regular", Bill, Words(40)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування правку 30.", "За-40"),
        ];
        DayVote[] votes =
        [
            new(1, Bill, "Поіменне голосування про підтримку поправки №30 до проекту Закону", "c2.p2", false),
            new(2, Bill, "Поіменне голосування про підтримку поправки №45 до проекту Закону", null, false),
        ];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(45, Assert.Single(day.Speeches).AmendmentNo);
    }

    [Fact]
    public void Speech_naming_the_amendment_voted_next_is_about_it_without_the_chair_naming_one()
    {
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Будь ласка."),
            U("i1", "ivchenko", "regular", Bill, "Прошу звернути увагу на правку номер 59. " + Words(40)),
            U("c2", "chair", "chair", Bill, "Ставлю на голосування.", "За-80"),
        ];
        DayVote[] votes = [new(1, Bill, "Поіменне голосування про підтримку поправки №59 до проекту Закону", "c2.p2", false)];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal((59, "amendment"), (Assert.Single(day.Speeches).AmendmentNo, day.Speeches[0].Type));
    }

    [Fact]
    public void Speech_mentioning_an_amendment_with_no_amendment_vote_after_it_is_not_about_one()
    {
        DayUtteranceText[] utterances =
        [
            U("c1", "chair", "chair", Bill, "Ставлю на голосування правку номер 3.", "За-25", "Будь ласка."),
            U("i1", "ivchenko", "regular", Bill, "Правка номер 3 була важлива. " + Words(40)),
        ];
        DayVote[] votes = [new(1, Bill, "Поіменне голосування про підтримку поправки №3 до проекту Закону", "c1.p2", false)];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(0, Assert.Single(day.Speeches).AmendmentNo);
    }

    [Fact]
    public void Question_with_a_vote_and_no_speeches_still_has_a_debate()
    {
        DayVote[] votes = [new(15919, Cancel, "Поіменне голосування про проект  Постанови про скасування рішення Верховної Ради України від 23.09.2021", null, false)];

        var day = DebateBuilder.BuildDay(Day, [], votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(new Debate(Cancel, Day, "5599", "5599-П3", "CANCEL"), Assert.Single(day.Debates));
        Assert.Empty(day.Speeches);
    }

    [Fact]
    public void Short_speech_without_other_markers_is_procedural()
    {
        DayUtteranceText[] utterances = [U("c1", "chair", "chair", Bill, "Будь ласка."), U("x", "ivchenko", "regular", Bill, "Прошу перенести розгляд.")];

        var day = DebateBuilder.BuildDay(Day, utterances, [], Questions, Reporters, Names, NoPassings);

        Assert.Equal("procedural", Assert.Single(day.Speeches).Type);
        Assert.Equal("OTHER", Assert.Single(day.Debates).Stage);
    }

    [Fact]
    public void Adopted_bill_vote_without_a_stated_stage_takes_it_from_the_passage()
    {
        DayUtteranceText[] utterances = [U("c1", "chair", "chair", Bill, "Голосуємо.", "За-280")];
        DayVote[] votes = [new(1, Bill, "Поіменне голосування про проект Закону про запобігання загрозам", "c1.p2", true)];
        var passings = new Dictionary<string, IReadOnlyList<string>> { ["5599"] = ["Закон прийнято"] };

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, passings);

        Assert.Equal(new VoteMeaning(VoteKind.Whole, 1, null, "passing_whole"), day.Votes[0].Meaning);
    }

    [Fact]
    public void Cancel_resolution_targets_the_family_bill()
    {
        DayUtteranceText[] utterances = [U("c1", "chair", "chair", Cancel, "Ставлю на голосування проект Постанови.", "За-73")];
        DayVote[] votes = [new(15917, Cancel, "Поіменне голосування про проект  Постанови про скасування рішення Верховної Ради України від 23.09.2021", "c1.p2", false)];

        var day = DebateBuilder.BuildDay(Day, utterances, votes, Questions, Reporters, Names, NoPassings);

        Assert.Equal(("5599", -1), (day.Votes[0].TargetNumber, day.Votes[0].Meaning.Polarity));
        Assert.Equal("CANCEL", Assert.Single(day.Debates).Stage);
    }
}
