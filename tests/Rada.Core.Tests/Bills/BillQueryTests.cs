using Rada.Core.Bills;

namespace Rada.Core.Tests.Bills;

public class BillQueryTests
{
    [Theory]
    [InlineData("5599", "5599", "5599")]
    [InlineData("№ 5599", "5599", "5599")]
    [InlineData(" 5599-п3 ", "5599-П3", "5599")]
    [InlineData("5599-P3", "5599-П3", "5599")]
    [InlineData("5599/П", "5599/П", "5599")]
    [InlineData("5599-Д", "5599-д", "5599")]
    [InlineData("2178–10", "2178-10", "2178")]
    public void Registration_numbers_are_read_the_way_the_register_writes_them(string text, string number, string family)
    {
        var query = BillQuery.Parse(text);

        Assert.Equal((number, family), (query.Number, query.FamilyKey));
    }

    [Theory]
    [InlineData("про олігархів")]
    [InlineData("")]
    [InlineData(null)]
    public void Words_are_not_a_number(string? text)
    {
        var query = BillQuery.Parse(text);

        Assert.Null(query.Number);
        Assert.Equal(text?.Trim() ?? "", query.Text);
    }

    [Fact]
    public void Spaces_inside_the_text_are_collapsed() => Assert.Equal("закон про", BillQuery.Parse("  закон   про ").Text);
}
