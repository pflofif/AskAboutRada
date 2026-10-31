using System.Text.Json;
using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

public class OutputValidatorTests
{
    // A reply of qwen3:8b to a speech on 5599 (prompt draft 1), shortened.
    private const string ModelReply = """
        {"arguments":[{"claim":"Законопроект не стосується реальних олігархів","polarity":"con","quote":{"paragraph":"p2","text":"цей закон не про олігархів"}}],
         "stance":{"rationale":"Закликає не голосувати.","evidence":["p2"],"target":"other_bill","label":"con"}}
        """;

    private static SpeechAnalysisOutput Output(int arguments = 1, string paragraph = "p1", string claim = "Твердження", string rationale = "Обґрунтування", string evidence = "p1") =>
        new([.. Enumerable.Range(0, arguments).Select(_ => new ArgumentOutput(claim, ArgumentPolarity.Pro, new QuoteOutput(paragraph, "цитата з чотирьох слів")))],
            new StanceOutput(rationale, [evidence], StanceTarget.Bill, StanceLabel.Pro));

    [Fact]
    public void Model_reply_reads_as_snake_case_json()
    {
        var output = JsonSerializer.Deserialize(ModelReply, AnalysisJson.Compact.SpeechAnalysisOutput)!;

        Assert.Equal((StanceTarget.OtherBill, StanceLabel.Con), (output.Stance.Target, output.Stance.Label));
        Assert.Equal(("p2", ArgumentPolarity.Con), (output.Arguments[0].Quote.Paragraph, output.Arguments[0].Polarity));
        Assert.Contains("\"target\":\"other_bill\"", JsonSerializer.Serialize(output, AnalysisJson.Compact.SpeechAnalysisOutput), StringComparison.Ordinal);
        Assert.Contains("\"claim\":\"Законопроект", JsonSerializer.Serialize(output, AnalysisJson.Compact.SpeechAnalysisOutput), StringComparison.Ordinal);
    }

    [Fact]
    public void Valid_output_has_no_errors()
    {
        Assert.Empty(OutputValidator.Validate(Output(arguments: 3, paragraph: "p2", evidence: "p2"), paragraphCount: 2));
        Assert.Empty(OutputValidator.Validate(Output(arguments: 0), paragraphCount: 1));
    }

    [Fact]
    public void Paragraphs_the_speech_does_not_have_are_errors()
    {
        var errors = OutputValidator.Validate(Output(paragraph: "p3", evidence: "p0"), paragraphCount: 2);

        Assert.Equal(["stance.evidence: абзацу p0 немає", "arguments[0].quote.paragraph: абзацу p3 немає"], errors);
    }

    [Fact]
    public void Too_many_arguments_and_too_long_texts_are_errors()
    {
        var errors = OutputValidator.Validate(Output(arguments: 4, claim: new string('а', 201), rationale: new string('б', 301)), paragraphCount: 1);

        Assert.Contains("stance.rationale довше за 300 символів", errors);
        Assert.Contains("більше 3 аргументів", errors);
        Assert.Contains("arguments[3].claim довше за 200 символів", errors);
    }

    [Theory]
    [InlineData("p1", 1, true)]
    [InlineData("p12", 12, true)]
    [InlineData("p13", 12, false)]
    [InlineData("p0", 3, false)]
    [InlineData("P1", 3, false)]
    [InlineData("[p1]", 3, false)]
    [InlineData("1", 3, false)]
    public void Paragraph_is_cited_as_the_input_numbers_it(string paragraph, int count, bool exists)
    {
        Assert.Equal(exists, OutputValidator.Exists(paragraph, count));
    }
}
