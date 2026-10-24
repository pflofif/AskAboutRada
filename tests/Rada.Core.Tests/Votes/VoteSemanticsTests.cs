using Rada.Core.Votes;

namespace Rada.Core.Tests.Votes;

/// <summary>Titles and chair phrases taken from the chronology and transcripts of bill 5599.</summary>
public class VoteSemanticsTests
{
    private const string BillTitle = "Поіменне голосування про проект  Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів) (№5599)";

    [Fact]
    public void Bill_vote_takes_its_stage_from_the_chair()
    {
        var basis = VoteSemantics.Classify(BillTitle, "Переходимо до голосування. Ставлю на голосування пропозицію про прийняття за основу проекту Закону про запобігання загрозам. За-275");
        var whole = VoteSemantics.Classify(BillTitle, "Тому ставлю питання про прийняття у другому читанні та в цілому у запропонованій комітетом редакції з техніко-юридичним доопрацюванням.");

        Assert.Equal(new VoteMeaning(VoteKind.Basis, 1, null, "chair_context"), basis);
        Assert.Equal(VoteKind.Whole, whole.Kind);
    }

    [Fact]
    public void Bill_vote_without_a_stage_is_an_adoption_of_unknown_stage()
    {
        Assert.Equal(new VoteMeaning(VoteKind.Adoption, 1, null, "title_bill"), VoteSemantics.Classify(BillTitle, null));
    }

    [Fact]
    public void Basis_and_whole_at_once_is_recognised()
    {
        Assert.Equal(VoteKind.BasisAndWhole, VoteSemantics.Classify(BillTitle, "Ставлю на голосування пропозицію про прийняття за основу та в цілому.").Kind);
        Assert.Equal(VoteKind.BasisAndWhole, VoteSemantics.Classify(
            "Відкрите голосування про включення до порядку денного та прийняття за основу та в цілому проекту Закону", null).Kind);
    }

    [Theory]
    [InlineData("Поіменне голосування про включення до порядку денного сесії проектів законів про запобігання загрозам", VoteKind.IncludeInAgenda)]
    [InlineData("Поіменне голосування про розгляд за скороченою процедурою проектів законів про запобігання загрозам", VoteKind.ShortenedProcedure)]
    [InlineData("Поіменне голосування про скорочення терміну підготовки до другого читання проекту Закону", VoteKind.ShortenDeadline)]
    [InlineData("Поіменне голосування про направлення на повторне перше читання проекту Закону", VoteKind.RepeatReading)]
    [InlineData("Поіменне голосування про пропозицію народного депутата України Веніславського Ф.В. шодо проекту Закону", VoteKind.Procedural)]
    [InlineData("Поіменне голосування про відсторонення Першого заступника Голови Верховної Ради України Стефанчука Р.О. від ведення пленарного засідання", VoteKind.Procedural)]
    [InlineData("Сигнальне голосування", VoteKind.Signal)]
    public void Procedural_votes_say_nothing_about_the_bill(string title, VoteKind kind)
    {
        var meaning = VoteSemantics.Classify(title, "Ставлю на голосування пропозицію про прийняття за основу.");

        Assert.Equal((kind, 0), (meaning.Kind, meaning.Polarity));
    }

    [Fact]
    public void Amendment_vote_carries_its_number()
    {
        var meaning = VoteSemantics.Classify("Поіменне голосування про підтримку поправки №934 до проекту Закону про запобігання загрозам", null);

        Assert.Equal(new VoteMeaning(VoteKind.Amendment, 0, 934, "amendment"), meaning);
    }

    [Fact]
    public void Voting_for_cancelling_the_decision_is_voting_against_the_bill()
    {
        var meaning = VoteSemantics.Classify(
            "Поіменне голосування про проект  Постанови про скасування рішення Верховної Ради України від 23.09.2021 про прийняття у другому читанні та в цілому проекту Закону",
            "Ставлю на голосування проект Постанови про скасування рішення");

        Assert.Equal((VoteKind.CancelResolution, -1), (meaning.Kind, meaning.Polarity));
    }

    [Theory]
    [InlineData("Поіменне голосування про пропозицію №1 Президента України до Закону України про внесення змін", VoteKind.PresidentialProposal)]
    [InlineData("Поіменне голосування про усунення неузгодженостей у тексті прийнятого Закону", VoteKind.Fix)]
    [InlineData("Поіменне голосування про уточнену редакцію, що розміщена у правій колонці", VoteKind.Fix)]
    [InlineData("Поіменне голосування про підтримку запиту народного депутата Гео Лероса", VoteKind.Procedural)]
    [InlineData("Поіменне голосування про рейтингове голосування за законопроекти", VoteKind.Procedural)]
    [InlineData("Поіменне голосування про пропозицію члена Комітету з питань національної безпеки Веніславського Ф.В.", VoteKind.Procedural)]
    [InlineData("Поіменне голосування про об'єднання обговорення та розгляд за скороченою процедурою проектів законів", VoteKind.ShortenedProcedure)]
    [InlineData("Поіменне голосування про скорочення наполовину терміну підготовки до другого читання проекту Закону", VoteKind.ShortenDeadline)]
    [InlineData("Поіменне голосування про попередню підтримку депутатського запиту Антона Яценка до Президента України", VoteKind.Procedural)]
    [InlineData("Поіменне голосування про проєкт Закону про внесення змін до Податкового кодексу України", VoteKind.Adoption)]
    [InlineData("Поіменне голосування про проєкт Постанови про дострокове припинення повноважень народного депутата", VoteKind.Adoption)]
    [InlineData("Поіменне голосування про щось зовсім нове", VoteKind.Other)]
    public void Explicit_rules_cover_proposals_fixes_and_procedure(string title, VoteKind kind)
    {
        Assert.Equal(kind, VoteSemantics.Classify(title, null).Kind);
    }

    [Fact]
    public void Single_vote_resolution_is_adopted_as_a_whole()
    {
        var meaning = VoteSemantics.Classify("Поіменне голосування про дострокове припинення повноважень народного депутата", null);

        Assert.Equal((VoteKind.Whole, 1), (meaning.Kind, meaning.Polarity));
    }

    [Fact]
    public void Stage_comes_from_the_passage_when_nothing_else_names_it()
    {
        Assert.Equal(VoteKind.Basis, VoteSemantics.FromPassings(["Прийнято за основу із скороч. строку підготовки"])!.Kind);
        Assert.Equal(VoteKind.BasisAndWhole, VoteSemantics.FromPassings(["Прийнято в першому читанні", "Закон прийнято"])!.Kind);
        Assert.Null(VoteSemantics.FromPassings(["Проект не прийнято"]));
    }

    [Fact]
    public void Rejection_is_against_the_bill()
    {
        Assert.Equal(-1, VoteSemantics.Classify("Поіменне голосування про повернення на доопрацювання суб'єкту права законодавчої ініціативи проекту Закону", null).Polarity);
        Assert.Equal(-1, VoteSemantics.Classify("Поіменне голосування про проект Постанови про відхилення проекту Закону України про деолігархізацію", null).Polarity);
    }
}
