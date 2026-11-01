extern alias web;

using Labels = web::Rada.Web.Labels;
using Links = web::Rada.Web.Links;
using Marks = web::Rada.Web.Marks;

namespace Rada.Web.Tests;

public class LabelsTests
{
    [Theory]
    [InlineData(1, "1 виступ")]
    [InlineData(2, "2 виступи")]
    [InlineData(5, "5 виступів")]
    [InlineData(11, "11 виступів")]
    [InlineData(12, "12 виступів")]
    [InlineData(21, "21 виступ")]
    [InlineData(22, "22 виступи")]
    [InlineData(111, "111 виступів")]
    public void Counts_take_the_ukrainian_plural_form(int n, string expected) =>
        Assert.Equal(expected, Labels.Count(n, "виступ", "виступи", "виступів").Replace(' ', ' '));

    [Fact]
    public void Bill_number_with_a_slash_keeps_the_slash_in_the_path() =>
        Assert.Equal("bills/5599/%D0%9F", Links.Bill("5599/П"));

    [Fact]
    public void Unknown_codes_are_shown_as_they_are() =>
        Assert.Equal(("NEW", "something"), (Labels.Stage("NEW"), Labels.VoteKind("something")));

    [Theory]
    [InlineData("pro", "bill", "за")]
    [InlineData("con", "bill", "проти")]
    [InlineData("unclear", "procedure", "про процедуру")]
    [InlineData("pro", "other_bill", "про інше")]
    public void Stance_of_a_speech_not_about_the_subject_names_what_it_is_about(string label, string target, string expected) =>
        Assert.Equal(expected, Labels.Stance(label, target));

    [Fact]
    public void Quotes_split_a_paragraph_without_changing_a_character()
    {
        const string Text = "Шановні колеги, цей закон обмежить вплив олігархів.";

        var pieces = Marks.Split(Text, [(16, 25), (20, 34), (41, 1000)]);

        Assert.Equal(Text, string.Concat(pieces.Select(p => p.Text)));
        Assert.Equal(["цей закон обмежить", "олігархів."], pieces.Where(p => p.Marked).Select(p => p.Text));
    }

    [Fact]
    public void Paragraph_without_quotes_is_one_piece() =>
        Assert.Equal("Дякую.", Assert.Single(Marks.Split("Дякую.", [])).Text);
}
