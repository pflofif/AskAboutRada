using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Rada.Analysis.Tests;

public class OllamaChatClientTests
{
    private const string Reply = """
        {"model":"qwen3:8b","created_at":"2026-11-01T10:00:00Z","message":{"role":"assistant","content":"{\"arguments\":[]}"},
         "done_reason":"stop","done":true,"total_duration":37400000000,"prompt_eval_count":2061,"eval_count":549}
        """;

    [Fact]
    public async Task Request_is_the_body_the_spike_sent()
    {
        var handler = new Handler(HttpStatusCode.OK, Reply);
        using var client = Client(handler);
        ChatMessage[] messages = [new(ChatRole.System, "Системний промпт."), new(ChatRole.User, "Промова.")];
        var options = new ChatOptions
        {
            Temperature = 0.7f,
            Seed = 42,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None },
            ResponseFormat = ChatResponseFormat.ForJsonSchema(PromptCatalog.SpeechAnalysisV1.Schema, "speech_analysis"),
            AdditionalProperties = new() { [OllamaChatClient.ContextSizeKey] = 4096 },
        };

        await client.GetResponseAsync(messages, options);

        var (path, body) = Assert.Single(handler.Requests);
        Assert.Equal("/api/chat", path);
        using var request = JsonDocument.Parse(body!);
        var root = request.RootElement;
        Assert.Equal(("qwen3:8b", false, false), (root.GetProperty("model").GetString(), root.GetProperty("stream").GetBoolean(), root.GetProperty("think").GetBoolean()));
        Assert.True(JsonElement.DeepEquals(PromptCatalog.SpeechAnalysisV1.Schema, root.GetProperty("format")));
        Assert.Equal([("system", "Системний промпт."), ("user", "Промова.")],
            root.GetProperty("messages").EnumerateArray().Select(m => (m.GetProperty("role").GetString(), m.GetProperty("content").GetString())));
        Assert.Equal(["temperature", "seed", "num_ctx"], root.GetProperty("options").EnumerateObject().Select(p => p.Name));
        Assert.Equal((0.7, 42, 4096), (root.GetProperty("options").GetProperty("temperature").GetDouble(),
            root.GetProperty("options").GetProperty("seed").GetInt32(), root.GetProperty("options").GetProperty("num_ctx").GetInt32()));
    }

    [Fact]
    public async Task Reply_gives_the_text_and_the_tokens()
    {
        using var client = Client(new Handler(HttpStatusCode.OK, Reply));

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Промова.")]);

        Assert.Equal("""{"arguments":[]}""", response.Text);
        Assert.Equal((2061L, 549L), (response.Usage!.InputTokenCount, response.Usage.OutputTokenCount));
        Assert.Equal(ChatFinishReason.Stop, response.FinishReason);
    }

    [Fact]
    public async Task Ollama_error_is_an_http_request_exception_with_its_message()
    {
        using var client = Client(new Handler(HttpStatusCode.NotFound, """{"error":"model \"qwen3:8b\" not found, try pulling it first"}"""));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Промова.")]));

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Contains("not found", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"models":[{"name":"qwen3:8b","model":"qwen3:8b","size":6000,"size_vram":6000}]}""", 1.0)]
    [InlineData("""{"models":[{"name":"qwen3:8b","model":"qwen3:8b","size":6000,"size_vram":4620}]}""", 0.77)]
    [InlineData("""{"models":[{"name":"bge-m3:latest","model":"bge-m3:latest","size":1200,"size_vram":1200}]}""", null)]
    [InlineData("""{"models":[]}""", null)]
    public async Task Vram_share_is_of_the_model_in_use(string running, double? share)
    {
        using var client = Client(new Handler(HttpStatusCode.OK, running));

        var actual = await client.VramShareAsync(CancellationToken.None);

        Assert.Equal(share, actual is null ? null : Math.Round(actual.Value, 2));
    }

    private static OllamaChatClient Client(Handler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") }, "qwen3:8b");

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<(string Path, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
