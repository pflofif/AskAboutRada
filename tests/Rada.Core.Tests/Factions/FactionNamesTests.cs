using Rada.Core.Factions;

namespace Rada.Core.Tests.Factions;

public class FactionNamesTests
{
    [Theory]
    [InlineData("Фракція політичної партії \"СЛУГА НАРОДУ\"", "Слуга народу")]
    [InlineData("Фракція політичної партії \"ОПОЗИЦІЙНА ПЛАТФОРМА-ЗА ЖИТТЯ\"", "Опозиційна платформа-за життя")]
    [InlineData("Фракція політичної партії Всеукраїнське об’єднання \"Батьківщина\"", "Батьківщина")]
    [InlineData("Фракція політичної партії \"Європейська солідарність\"", "Європейська солідарність")]
    [InlineData("Фракція політичної партії \"ГОЛОС\"", "Голос")]
    [InlineData("Депутатська група \"ДОВІРА\"", "Довіра")]
    [InlineData("Депутатська група \"За майбутнє\"", "За майбутнє")]
    [InlineData("Депутатська група \"Партія \"За майбутнє\"", "Партія За майбутнє")]
    [InlineData("Депутатська група \"Платформа за життя та мир\" у Верховній Раді України", "Платформа за життя та мир")]
    [InlineData("Депутатська група \"Відновлення України\" у Верховній Раді України", "Відновлення України")]
    [InlineData("Позафракційні", "Позафракційні")]
    public void Short_name_is_the_quoted_part_in_sentence_case_when_written_in_capitals(string official, string expected) =>
        Assert.Equal(expected, FactionNames.ShortName(official));
}
