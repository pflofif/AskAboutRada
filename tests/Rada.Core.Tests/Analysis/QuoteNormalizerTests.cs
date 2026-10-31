using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

public class QuoteNormalizerTests
{
    [Fact]
    public void Apostrophes_quotes_dashes_spaces_and_case_are_folded()
    {
        var normalized = QuoteNormalizer.Normalize("Це «Наш» проект —  п’ять\nзмінʼ");

        Assert.Equal("це \"наш\" проект - п'ять змін", normalized.Text);
    }

    [Fact]
    public void Edge_punctuation_and_ellipses_are_trimmed()
    {
        Assert.Equal("закон треба ухвалити", QuoteNormalizer.Normalize("… «Закон треба ухвалити!»").Text);
    }

    [Fact]
    public void New_spelling_of_proekt_reads_as_the_old_one()
    {
        Assert.Equal(QuoteNormalizer.Normalize("цей проект закону").Text, QuoteNormalizer.Normalize("цей проєкт закону").Text);
    }

    [Fact]
    public void Latin_look_alikes_inside_Cyrillic_words_become_Cyrillic()
    {
        // "i" and "o" are Latin here; "online" has no Cyrillic letter and stays Latin.
        Assert.Equal("інформація про online", QuoteNormalizer.Normalize("iнформація прo online").Text);
    }

    [Fact]
    public void Decomposed_letter_is_composed_and_maps_to_both_original_characters()
    {
        var normalized = QuoteNormalizer.Normalize("Україна");

        Assert.Equal("україна", normalized.Text);
        Assert.Equal((4, 6), normalized.ToOriginal(4, 5));
    }

    [Fact]
    public void Normalized_span_maps_back_to_the_original()
    {
        const string original = "  Шановні   колеги, «Слуга народу»!";
        var normalized = QuoteNormalizer.Normalize(original);
        var at = normalized.Text.IndexOf("колеги, \"слуга", StringComparison.Ordinal);

        var (start, end) = normalized.ToOriginal(at, at + "колеги, \"слуга".Length);

        Assert.Equal("колеги, «Слуга", original[start..end]);
    }

    [Fact]
    public void Words_ignore_apostrophes_and_hyphens_at_their_edges()
    {
        var words = QuoteNormalizer.Words("п'ять - 'слово' пів-року");

        Assert.Equal(["п'ять", "слово", "пів-року"], words.Select(w => w.Word));
    }
}
