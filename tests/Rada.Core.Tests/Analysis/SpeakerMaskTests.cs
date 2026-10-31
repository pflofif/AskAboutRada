using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

/// <summary>Self-introductions and mentions from real speeches of the M3 sample (research/spikes/m3_sample.sql).</summary>
public class SpeakerMaskTests
{
    // FactionNames.ShortName of the factions and groups of the 9th convocation (rada_factions).
    private static readonly string[] Factions =
    [
        "Слуга народу", "Опозиційна платформа-за життя", "Батьківщина", "Європейська солідарність", "Голос",
        "За майбутнє", "Довіра", "Партія За майбутнє", "Платформа за життя та мир", "Відновлення України",
    ];

    private static string Mask(string text, string surname, string forename, string? patronymic = null) =>
        SpeakerMask.Create([new PersonNameForm(surname, forename, patronymic)], Factions).Mask(text).Text;

    [Theory]
    [InlineData("Андрій Ніколаєнко, фракція \"Батьківщина\". Колеги, вся ця історія", "Ніколаєнко", "Андрій", "Іванович",
        "[ПРОМОВЕЦЬ], фракція [ФРАКЦІЯ]. Колеги, вся ця історія")]
    [InlineData("Шановний головуючий! Колтунович, \"Опозиційна платформа – За життя\". Наша фракція подала 384 поравки.", "Колтунович", "Олександр", "Сергійович",
        "Шановний головуючий! [ПРОМОВЕЦЬ], [ФРАКЦІЯ]. Наша фракція подала 384 поравки.")]
    [InlineData("Німченко Василь Іванович, \"Опозиційна платформа – За життя\". Стосовно наданої нами Постанови", "Німченко", "Василь", "Іванович",
        "[ПРОМОВЕЦЬ], [ФРАКЦІЯ]. Стосовно наданої нами Постанови")]
    [InlineData("Олексій Гончаренко, \"Європейська солідарність\". Шановні друзі", "Гончаренко", "Олексій", "Олексійович",
        "[ПРОМОВЕЦЬ], [ФРАКЦІЯ]. Шановні друзі")]
    [InlineData("Шановні колеги, Михайло Цимбалюк, \"Батьківщина\". Саме життя", "Цимбалюк", "Михайло", "Михайлович",
        "Шановні колеги, [ПРОМОВЕЦЬ], [ФРАКЦІЯ]. Саме життя")]
    [InlineData("Шановні колеги, депутатська група \"Партія \"За майбутнє\" обов’язково підтримає законопроект", "Скороход", "Анна", "Костянтинівна",
        "Шановні колеги, депутатська група [ФРАКЦІЯ] обов’язково підтримає законопроект")]
    public void Self_introduction_hides_the_speaker_and_the_faction(string text, string surname, string forename, string patronymic, string expected)
    {
        Assert.Equal(expected, Mask(text, surname, forename, patronymic));
    }

    [Fact]
    public void Surname_is_masked_in_any_case_form_and_with_initials()
    {
        Assert.Equal("правка 77 [ПРОМОВЕЦЬ] не голосувалася", Mask("правка 77 Пушкаренка не голосувалася", "Пушкаренко", "Артур"));
        Assert.Equal("пропозиція [ПРОМОВЕЦЬ] щодо", Mask("пропозиція Веніславського Ф.В. щодо", "Веніславський", "Федір", "Володимирович"));
        Assert.Equal("[ПРОМОВЕЦЬ] звернувся", Mask("Федора Веніславського звернувся", "Веніславський", "Федір", "Володимирович"));
    }

    [Fact]
    public void Other_people_and_ordinary_words_stay()
    {
        Assert.Equal("(автори Медведчук, [ПРОМОВЕЦЬ]) більше року", Mask("(автори Медведчук, Колтунович) більше року", "Колтунович", "Олександр"));
        // "мороз" written in lower case is the weather, not the speaker.
        Assert.Equal("[ПРОМОВЕЦЬ], 59 виборчий округ. Вдарив мороз", Mask("Мороз Володимир, 59 виборчий округ. Вдарив мороз", "Мороз", "Володимир"));
    }

    [Fact]
    public void One_word_faction_names_are_masked_only_as_names()
    {
        Assert.Equal("фракція [ФРАКЦІЯ] і група [ФРАКЦІЯ]", Mask("фракція Голос і група \"ДОВІРА\"", "Тест", "Тест"));
        Assert.Equal("Голос опозиції треба чути, довіра втрачена, батьківщина одна",
            Mask("Голос опозиції треба чути, довіра втрачена, батьківщина одна", "Тест", "Тест"));
        Assert.Equal("вас були разом з олігархічними групами голоси.", Mask("вас були разом з олігархічними групами голоси.", "Тест", "Тест"));
    }

    [Fact]
    public void Faction_names_of_several_words_and_abbreviations_are_masked_anywhere()
    {
        Assert.Equal("ставитися до [ФРАКЦІЯ], до [ФРАКЦІЯ], до фракції Ляшка", Mask("ставитися до ОПЗЖ, до \"Батьківщини\", до фракції Ляшка", "Тест", "Тест"));
        Assert.Equal("Від [ФРАКЦІЯ] ми хочемо подякувати", Mask("Від \"Європейської солідарності\" ми хочемо подякувати", "Тест", "Тест"));
        Assert.Equal("керівник [ФРАКЦІЯ] сказав", Mask("керівник Слуги народу сказав", "Тест", "Тест"));
        Assert.Equal("відповідальність за майбутнє країни", Mask("відповідальність за майбутнє країни", "Тест", "Тест"));
    }

    [Fact]
    public void Masked_offsets_map_back_to_the_original()
    {
        const string original = "Олексій Гончаренко, \"Європейська солідарність\". Шановні друзі";
        var masked = SpeakerMask.Create([new PersonNameForm("Гончаренко", "Олексій", null)], Factions).Mask(original);
        var at = masked.Text.IndexOf("[ФРАКЦІЯ]. Шановні", StringComparison.Ordinal);

        var (start, end) = masked.ToOriginal(at, at + "[ФРАКЦІЯ]. Шановні".Length);

        Assert.Equal("\"Європейська солідарність\". Шановні", original[start..end]);
        Assert.Equal(", ", original[masked.ToOriginal(11, 13).Start..masked.ToOriginal(11, 13).End]);
    }

    [Fact]
    public void Text_without_names_is_unchanged()
    {
        var masked = SpeakerMask.Create([], []).Mask("Шановні колеги!");

        Assert.Equal(("Шановні колеги!", 0), (masked.Text, masked.Spans.Count));
    }
}
