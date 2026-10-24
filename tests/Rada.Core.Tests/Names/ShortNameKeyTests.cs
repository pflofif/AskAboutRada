using Rada.Core.Names;

namespace Rada.Core.Tests.Names;

public class ShortNameKeyTests
{
    [Theory]
    [InlineData("Разумков Д.О.")]
    [InlineData("РАЗУМКОВ Д.О.")]
    [InlineData("Разумков Д. О.")]
    [InlineData("  Разумков   Д.О  ")]
    public void Chronology_and_ParlaMint_spellings_give_the_same_key(string shortName)
    {
        var fromParlaMint = ShortNameKey.FromParts("Разумков", "Дмитро", "Олександрович");

        Assert.Equal("разумков|до", fromParlaMint);
        Assert.Equal(fromParlaMint, ShortNameKey.FromShortName(shortName));
    }

    [Theory]
    [InlineData("В'ятрович В.М.")]
    [InlineData("В’ятрович В.М.")]
    [InlineData("Вʼятрович В.М.")]
    public void Apostrophe_variants_are_unified(string shortName)
    {
        Assert.Equal(ShortNameKey.FromParts("В’ятрович", "Володимир", "Михайлович"), ShortNameKey.FromShortName(shortName));
    }

    [Fact]
    public void Hyphenated_surname_is_kept_whole()
    {
        Assert.Equal("климпуш-цинцадзе|іо", ShortNameKey.FromShortName("Климпуш-Цинцадзе І.О."));
    }

    [Fact]
    public void Missing_patronymic_gives_a_single_initial()
    {
        Assert.Equal("джемілєв|м", ShortNameKey.FromParts("Джемілєв", "Мустафа", null));
        Assert.Equal("джемілєв|м", ShortNameKey.FromShortName("Джемілєв М."));
    }

    [Theory]
    [InlineData("Електронна реєстація")]
    [InlineData("ГОЛОВУЮЧИЙ.")]
    [InlineData("")]
    [InlineData(null)]
    public void Text_that_is_not_a_short_name_gives_null(string? text)
    {
        Assert.Null(ShortNameKey.FromShortName(text));
    }
}
