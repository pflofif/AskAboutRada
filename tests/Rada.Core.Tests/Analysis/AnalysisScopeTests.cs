using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

public class AnalysisScopeTests
{
    [Fact]
    public void Every_analysed_speech_type_is_named_in_words_in_the_input()
    {
        Assert.All(AnalysisScope.SpeechTypes, type =>
        {
            var message = AnalysisInput.Render(new AnalysisSubject("5599", "5599", "Проект Закону", "R1", type, 0), []);
            Assert.DoesNotContain(type, message, StringComparison.Ordinal);
        });
        Assert.DoesNotContain("procedural", AnalysisScope.SpeechTypes);
    }

    [Fact]
    public void M3_set_is_5599_and_twenty_other_families()
    {
        Assert.Equal("5599", AnalysisScope.M3Families[0]);
        Assert.Equal(21, AnalysisScope.M3Families.Distinct().Count());
        Assert.Equal(AnalysisScope.M3Families.Count, AnalysisScope.M3Families.Distinct().Count());
    }
}
