using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace Rada.Analysis;

/// <summary>
/// <see cref="IChatClient"/> over Ollama's /api/chat, one answer per request: a JSON schema goes as <c>format</c>,
/// <see cref="ReasoningEffort.None"/> as <c>think: false</c>, and the context size from <see cref="ContextSizeKey"/>
/// among the additional properties. <paramref name="http"/> has Ollama's base address (http://localhost:11434/).
/// </summary>
public sealed class OllamaChatClient(HttpClient http, string model) : IChatClient
{
    /// <summary>Ollama's <c>num_ctx</c>: the context window, prompt and answer together.</summary>
    public const string ContextSizeKey = "num_ctx";

    private static readonly JsonElement AnyJson = JsonDocument.Parse("\"json\"").RootElement.Clone();

    private readonly ChatClientMetadata _metadata = new("ollama", http.BaseAddress, model);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = new OllamaChatRequest(
            options?.ModelId ?? model,
            [.. messages.Select(m => new OllamaMessage(m.Role.Value, m.Text))],
            options?.ResponseFormat switch
            {
                ChatResponseFormatJson { Schema: { } schema } => schema,
                ChatResponseFormatJson => AnyJson,
                _ => null,
            },
            Stream: false,
            Think: options?.Reasoning?.Effort is { } effort ? effort != ReasoningEffort.None : null,
            new OllamaOptions(options?.Temperature, options?.Seed, options?.TopP, options?.TopK, options?.MaxOutputTokens,
                options?.AdditionalProperties?.TryGetValue(ContextSizeKey, out int contextSize) == true ? contextSize : null));

        using var response = await http.PostAsJsonAsync("api/chat", request, OllamaJson.Default.OllamaChatRequest, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Ollama answered {(int)response.StatusCode}: {body}", null, response.StatusCode);
        }

        var reply = await response.Content.ReadFromJsonAsync(OllamaJson.Default.OllamaChatResponse, cancellationToken)
            ?? throw new JsonException("Ollama sent an empty reply.");
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply.Message?.Content ?? ""))
        {
            ModelId = reply.Model,
            FinishReason = reply.DoneReason == "length" ? ChatFinishReason.Length : ChatFinishReason.Stop,
            Usage = new UsageDetails
            {
                InputTokenCount = reply.PromptEvalCount,
                OutputTokenCount = reply.EvalCount,
                TotalTokenCount = reply.PromptEvalCount + reply.EvalCount,
            },
            RawRepresentation = reply,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    /// <summary>
    /// The share of the model held in VRAM (1 when all of it); null when it is not loaded. On a 6 GB GPU, other programs
    /// can push part of qwen3:8b to the CPU, and a call then takes twice as long.
    /// </summary>
    public async Task<double?> VramShareAsync(CancellationToken cancellationToken)
    {
        var running = await http.GetFromJsonAsync("api/ps", OllamaJson.Default.OllamaRunning, cancellationToken);
        var loaded = running?.Models?.FirstOrDefault(m => m.Name == model || m.Model == model);
        return loaded is { Size: > 0 } ? (double)loaded.SizeVram / loaded.Size : null;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null
        : serviceType == typeof(ChatClientMetadata) ? _metadata
        : serviceType.IsInstanceOfType(this) ? this
        : null;

    /// <summary>The <see cref="HttpClient"/> belongs to whoever made it.</summary>
    public void Dispose()
    {
    }
}

internal sealed record OllamaChatRequest(string Model, IReadOnlyList<OllamaMessage> Messages, JsonElement? Format, bool Stream, bool? Think, OllamaOptions Options);

internal sealed record OllamaMessage(string Role, string Content);

internal sealed record OllamaOptions(float? Temperature, long? Seed, float? TopP, int? TopK, int? NumPredict, int? NumCtx);

internal sealed record OllamaChatResponse(string? Model, OllamaMessage? Message, string? DoneReason, int? PromptEvalCount, int? EvalCount);

internal sealed record OllamaRunning(IReadOnlyList<OllamaRunningModel>? Models);

internal sealed record OllamaRunningModel(string? Name, string? Model, long Size, long SizeVram);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OllamaChatRequest))]
[JsonSerializable(typeof(OllamaChatResponse))]
[JsonSerializable(typeof(OllamaRunning))]
internal sealed partial class OllamaJson : JsonSerializerContext;
