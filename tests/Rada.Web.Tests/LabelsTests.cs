extern alias web;

using Labels = web::Rada.Web.Labels;
using Links = web::Rada.Web.Links;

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
}
