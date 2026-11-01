using Microsoft.Extensions.AI;

namespace Rada.Analysis.Tests;

/// <summary>Answers from a script, one per call, and remembers what each call was asked.</summary>
internal sealed class FakeChatClient(params Func<ChatResponse>[] answers) : IChatClient
{
    private int _next;

    public List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public static Func<ChatResponse> Answer(string text, int tokensIn = 2000, int tokensOut = 500) =>
        () => new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = new UsageDetails { InputTokenCount = tokensIn, OutputTokenCount = tokensOut } };

    public static Func<ChatResponse> Fail(Exception exception) => () => throw exception;

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add(([.. messages], options));
        return Task.FromResult(answers[_next++]());
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
