using System.Text.Json;
using Microsoft.Extensions.AI;
using Rada.Core.Analysis;

namespace Rada.Analysis.Tests;

public class SpeechAnalyzerTests
{
    private const string Message = "Предмет розгляду: № 5599 — Проект Закону\nЕтап: перше читання\nТип виступу: обговорення\n\nПромова:\n[p1] Шановні колеги!\n[p2] Закон потрібен.";

    private const string Valid = """
        {"arguments":[{"claim":"Закон потрібен.","polarity":"pro","quote":{"paragraph":"p2","text":"Закон потрібен"}}],
         "stance":{"rationale":"Закликає підтримати.","evidence":["p2"],"target":"bill","label":"pro"}}
        """;

    private const string CitesMissingParagraph = """
        {"arguments":[{"claim":"Закон потрібен.","polarity":"pro","quote":{"paragraph":"p9","text":"Закон потрібен"}}],
         "stance":{"rationale":"Закликає підтримати.","evidence":["p2"],"target":"bill","label":"pro"}}
        """;

    [Fact]
    public async Task Valid_output_takes_one_call()
    {
        var client = new FakeChatClient(FakeChatClient.Answer(Valid));

        var call = await Analyzer(client).AnalyzeAsync(Message, 2, 1, CancellationToken.None);

        Assert.Equal((AnalysisRunStatus.Ok, 1, (string?)null, (string?)null), (call.Status, call.Attempts, call.RawOutput, call.Error));
        Assert.Equal(StanceLabel.Pro, call.Output!.Stance.Label);
        Assert.Equal((2000, 500), (call.TokensIn, call.TokensOut));
        Assert.Single(client.Calls);
    }

    [Fact]
    public async Task Invalid_output_goes_back_once_with_the_checks_it_failed()
    {
        var client = new FakeChatClient(FakeChatClient.Answer(CitesMissingParagraph), FakeChatClient.Answer(Valid));

        var call = await Analyzer(client).AnalyzeAsync(Message, 2, 1, CancellationToken.None);

        Assert.Equal((AnalysisRunStatus.Ok, 2), (call.Status, call.Attempts));
        Assert.Equal((4000, 1000), (call.TokensIn, call.TokensOut));
        var repair = client.Calls[1].Messages;
        Assert.Equal([ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.User], repair.Select(m => m.Role));
        Assert.Equal(CitesMissingParagraph, repair[2].Text);
        Assert.Equal("Відповідь не пройшла перевірку: arguments[0].quote.paragraph: абзацу p9 немає. Поверни виправлений JSON за схемою.", repair[3].Text);
    }

    [Fact]
    public async Task Second_invalid_output_is_recorded_as_invalid_without_an_output()
    {
        var client = new FakeChatClient(FakeChatClient.Answer(CitesMissingParagraph), FakeChatClient.Answer(CitesMissingParagraph + " "));

        var call = await Analyzer(client).AnalyzeAsync(Message, 2, 1, CancellationToken.None);

        Assert.Equal((AnalysisRunStatus.Invalid, 2, (SpeechAnalysisOutput?)null), (call.Status, call.Attempts, call.Output));
        Assert.Equal(CitesMissingParagraph + " ", call.RawOutput);
        Assert.Equal("arguments[0].quote.paragraph: абзацу p9 немає", call.Error);
    }

    [Theory]
    [InlineData("Ось аналіз промови: позиція — за.")]
    [InlineData("""{"arguments":[{"polarity":"pro","quote":{"paragraph":"p2","text":"Закон потрібен"}}],"stance":{"rationale":"Так.","evidence":[],"target":"bill","label":"pro"}}""")]
    [InlineData("""{"arguments":[],"stance":{"rationale":null,"evidence":[],"target":"bill","label":"pro"}}""")]
    [InlineData("""{"arguments":[],"stance":{"rationale":"Так.","evidence":[],"target":"subject","label":"pro"}}""")]
    public async Task Answer_outside_the_schema_is_not_an_output(string answer)
    {
        var client = new FakeChatClient(FakeChatClient.Answer(answer), FakeChatClient.Answer(answer));

        var call = await Analyzer(client).AnalyzeAsync(Message, 2, 1, CancellationToken.None);

        Assert.Equal(AnalysisRunStatus.Invalid, call.Status);
        Assert.StartsWith("не відповідає схемі: ", call.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_call_is_an_error_and_takes_no_repair()
    {
        var refused = new FakeChatClient(FakeChatClient.Fail(new HttpRequestException("Connection refused")));
        var timedOut = new FakeChatClient(FakeChatClient.Fail(new TaskCanceledException("The request timed out.")));

        var first = await Analyzer(refused).AnalyzeAsync(Message, 2, 1, CancellationToken.None);
        var second = await Analyzer(timedOut).AnalyzeAsync(Message, 2, 1, CancellationToken.None);

        Assert.Equal((AnalysisRunStatus.Error, 1, "Connection refused"), (first.Status, first.Attempts, first.Error));
        Assert.Equal((AnalysisRunStatus.Error, "The request timed out."), (second.Status, second.Error));
    }

    [Fact]
    public async Task Cancelling_stops_the_call_instead_of_recording_an_error()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Analyzer(new FakeChatClient(FakeChatClient.Answer(Valid))).AnalyzeAsync(Message, 2, 1, cancelled.Token));
    }

    [Fact]
    public async Task Call_carries_the_prompt_the_schema_and_the_settings()
    {
        var client = new FakeChatClient(FakeChatClient.Answer(Valid));

        await Analyzer(client).AnalyzeAsync(Message, 2, 3, CancellationToken.None);

        var (messages, options) = client.Calls[0];
        Assert.Equal([PromptCatalog.SpeechAnalysisV1.System, Message], messages.Select(m => m.Text));
        Assert.Equal((0.7f, 44L, ReasoningEffort.None), (options!.Temperature, options.Seed, options.Reasoning!.Effort));
        var format = Assert.IsType<ChatResponseFormatJson>(options.ResponseFormat);
        Assert.True(JsonElement.DeepEquals(PromptCatalog.SpeechAnalysisV1.Schema, format.Schema!.Value));
        Assert.Equal(4096, options.AdditionalProperties![OllamaChatClient.ContextSizeKey]);
    }

    [Theory]
    [InlineData(5192, 4096)]
    [InlineData(5194, 8192)]
    [InlineData(13384, 8192)]
    [InlineData(13386, 16384)]
    public void Context_grows_with_the_speech_as_in_the_spike(int characters, int contextSize) =>
        Assert.Equal(contextSize, SpeechAnalyzer.ContextSize("", new string('а', characters)));

    private static SpeechAnalyzer Analyzer(IChatClient client) => new(client, PromptCatalog.SpeechAnalysisV1, new AnalysisSettings(0.7));
}
