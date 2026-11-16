using System.Text.Json;
using Microsoft.Extensions.AI;
using Rada.Core.Analysis;

namespace Rada.Testing;

/// <summary>
/// A stand-in for the model: one argument quoting the first six words of p1 as the model saw them, and the stance pro,
/// or con for a seed in <see cref="ConSeeds"/>. <see cref="Fail"/> makes the given call (from 1) throw, and
/// <see cref="Garble"/> makes it answer <see cref="Garbled"/>, which is not JSON.
/// </summary>
public sealed class EchoChatClient : IChatClient
{
    public const string Garbled = "Ось аналіз промови: позиція — за.";

    public int Calls { get; private set; }

    public HashSet<long> ConSeeds { get; init; } = [];

    public Func<int, Exception?> Fail { get; init; } = _ => null;

    public Func<int, bool> Garble { get; init; } = _ => false;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Fail(Calls) is { } exception)
        {
            throw exception;
        }

        if (Garble(Calls))
        {
            return Task.FromResult(Response(Garbled));
        }

        // The speech is the first user message; a repair adds the checks the answer failed after it.
        var message = messages.First(m => m.Role == ChatRole.User).Text;
        var first = message.Split('\n').First(line => line.StartsWith("[p1] ", StringComparison.Ordinal))[5..];
        var quote = string.Join(' ', first.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6));
        var label = options?.Seed is { } seed && ConSeeds.Contains(seed) ? StanceLabel.Con : StanceLabel.Pro;
        var output = new SpeechAnalysisOutput(
            [new ArgumentOutput("Твердження.", ArgumentPolarity.Pro, new QuoteOutput("p1", quote))],
            new StanceOutput("Обґрунтування.", ["p1"], StanceTarget.Bill, label));
        return Task.FromResult(Response(JsonSerializer.Serialize(output, AnalysisJson.Compact.SpeechAnalysisOutput)));
    }

    private static ChatResponse Response(string text) => new(new ChatMessage(ChatRole.Assistant, text))
    {
        Usage = new UsageDetails { InputTokenCount = 2000, OutputTokenCount = 500 },
    };

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
