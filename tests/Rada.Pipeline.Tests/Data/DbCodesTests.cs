using System.Text.Json;
using Rada.Core.Analysis;
using Rada.Core.Votes;
using Rada.Data;

namespace Rada.Pipeline.Tests.Data;

public class DbCodesTests
{
    [Fact]
    public void Codes_are_snake_case_names()
    {
        Assert.Equal("basis_and_whole", DbCodes.Of(VoteKind.BasisAndWhole));
        Assert.Equal("other_bill", DbCodes.Of(StanceTarget.OtherBill));
        Assert.Equal("exact", DbCodes.Of(QuoteVerification.Exact));
        Assert.Equal("invalid", DbCodes.Of(AnalysisRunStatus.Invalid));
    }

    [Fact]
    public void Column_names_are_snake_case_property_names()
    {
        Assert.Equal("vote_event_id", DbCodes.SnakeCase("VoteEventId"));
        Assert.Equal("sha256", DbCodes.SnakeCase("Sha256"));
        Assert.Equal("at", DbCodes.SnakeCase("At"));
    }

    [Fact]
    public void Stored_labels_targets_and_polarities_are_the_names_in_the_model_output()
    {
        Assert.All(Enum.GetValues<StanceLabel>(), v => Assert.Equal(JsonName(v), DbCodes.Of(v)));
        Assert.All(Enum.GetValues<StanceTarget>(), v => Assert.Equal(JsonName(v), DbCodes.Of(v)));
        Assert.All(Enum.GetValues<ArgumentPolarity>(), v => Assert.Equal(JsonName(v), DbCodes.Of(v)));
    }

    private static string JsonName<T>(T value) where T : struct, Enum => JsonSerializer.Serialize(value).Trim('"');
}
