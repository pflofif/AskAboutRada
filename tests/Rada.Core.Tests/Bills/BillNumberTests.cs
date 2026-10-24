using Rada.Core.Bills;

namespace Rada.Core.Tests.Bills;

public class BillNumberTests
{
    [Theory]
    [InlineData("5599", "5599", BillRole.Main)]
    [InlineData("1234а", "1234а", BillRole.Main)]
    [InlineData("5599-1", "5599", BillRole.Alternative)]
    [InlineData("2178-10", "2178", BillRole.Alternative)]
    [InlineData("5599-д", "5599", BillRole.Revised)]
    [InlineData("1182-1-д", "1182", BillRole.Revised)]
    [InlineData("11416-д-1", "11416", BillRole.Alternative)]
    [InlineData("5599/П", "5599", BillRole.Resolution)]
    [InlineData("5599-П", "5599", BillRole.Resolution)]
    [InlineData("5599-П11", "5599", BillRole.Resolution)]
    [InlineData("5599-1/П", "5599", BillRole.Resolution)]
    [InlineData("5599-д-П2", "5599", BillRole.Resolution)]
    [InlineData(" 5599-П3 ", "5599", BillRole.Resolution)]
    public void Splits_number_into_family_and_role(string value, string family, BillRole role)
    {
        var number = BillNumber.Parse(value);

        Assert.NotNull(number);
        Assert.Equal(family, number.FamilyKey);
        Assert.Equal(role, number.Role);
        Assert.Equal(value.Trim(), number.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("5599-x")]
    public void Not_a_bill_number_gives_null(string? value)
    {
        Assert.Null(BillNumber.Parse(value));
    }
}
