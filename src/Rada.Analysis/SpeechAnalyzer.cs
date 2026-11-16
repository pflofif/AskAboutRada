using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Rada.Core.Analysis;

namespace Rada.Analysis;

/// <summary>
/// What one call of the model gave: an output (<see cref="AnalysisOk"/>), an answer that failed the checks after the
/// repair (<see cref="AnalysisInvalid"/>), or a request that failed (<see cref="AnalysisFailed"/>). Closed, so a switch
/// that handles these needs no default arm, and a new kind breaks the build until it is handled.
/// </summary>
/// <param name="Attempts">2 after the repair attempt.</param>
public closed record AnalysisCall(int Attempts, int? TokensIn, int? TokensOut, int LatencyMs)
{
    public AnalysisRunStatus Status => this switch
    {
        AnalysisOk => AnalysisRunStatus.Ok,
        AnalysisInvalid => AnalysisRunStatus.Invalid,
        AnalysisFailed => AnalysisRunStatus.Error,
    };
}

public sealed record AnalysisOk(SpeechAnalysisOutput Output, int Attempts, int? TokensIn, int? TokensOut, int LatencyMs)
    : AnalysisCall(Attempts, TokensIn, TokensOut, LatencyMs);

/// <param name="RawOutput">The last answer as returned.</param>
/// <param name="Error">The checks it failed.</param>
public sealed record AnalysisInvalid(string RawOutput, string Error, int Attempts, int? TokensIn, int? TokensOut, int LatencyMs)
    : AnalysisCall(Attempts, TokensIn, TokensOut, LatencyMs);

/// <param name="RawOutput">The answer the failed request was to repair; null when the first request failed.</param>
/// <param name="Error">Why the request failed.</param>
public sealed record AnalysisFailed(string? RawOutput, string Error, int Attempts, int? TokensIn, int? TokensOut, int LatencyMs)
    : AnalysisCall(Attempts, TokensIn, TokensOut, LatencyMs);

/// <summary>
/// One call of the model for one speech (design M3 §6–7): the prompt, the output schema and the settings. An invalid
/// output goes back once with the checks it failed; a second one is recorded as invalid, and nothing is made up.
/// </summary>
public sealed class SpeechAnalyzer(IChatClient client, SpeechPrompt prompt, AnalysisSettings settings)
{
    public const int MaxAttempts = 2;

    /// <param name="runNo">1 for the first run of the speech; it sets the seed.</param>
    public async Task<AnalysisCall> AnalyzeAsync(string userMessage, int paragraphCount, int runNo, CancellationToken cancellationToken)
    {
        List<ChatMessage> messages = [new(ChatRole.System, prompt.System), new(ChatRole.User, userMessage)];
        var options = Options(userMessage, runNo);
        var started = Stopwatch.GetTimestamp();
        int? tokensIn = null, tokensOut = null;
        string? raw = null;
        for (var attempt = 1; ; attempt++)
        {
            ChatResponse response;
            try
            {
                response = await client.GetResponseAsync(messages, options, cancellationToken);
            }
            catch (Exception e) when ((e is HttpRequestException or TaskCanceledException or JsonException) && !cancellationToken.IsCancellationRequested)
            {
                return new AnalysisFailed(raw, e.Message, attempt, tokensIn, tokensOut, Elapsed(started));
            }

            tokensIn = Add(tokensIn, response.Usage?.InputTokenCount);
            tokensOut = Add(tokensOut, response.Usage?.OutputTokenCount);
            raw = response.Text;
            var (output, errors) = Check(raw, paragraphCount);
            if (output is not null && errors.Count == 0)
            {
                return new AnalysisOk(output, attempt, tokensIn, tokensOut, Elapsed(started));
            }

            var error = string.Join("; ", errors);
            if (attempt == MaxAttempts)
            {
                return new AnalysisInvalid(raw, error, attempt, tokensIn, tokensOut, Elapsed(started));
            }

            messages.Add(new ChatMessage(ChatRole.Assistant, raw));
            messages.Add(new ChatMessage(ChatRole.User, $"Відповідь не пройшла перевірку: {error}. Поверни виправлений JSON за схемою."));
        }
    }

    /// <summary>
    /// As in the spike: about two characters a token, plus 1 500 for the answer. A 6 GB GPU holds qwen3:8b with
    /// 4 096 entirely; with 8 192 a sixth of it goes to the CPU.
    /// </summary>
    public static int ContextSize(string system, string userMessage)
    {
        var tokens = (system.Length + userMessage.Length) / 2 + 1500;
        return tokens <= 4096 ? 4096 : tokens <= 8192 ? 8192 : 16384;
    }

    /// <summary>The output, if the answer parses, and the checks it fails (in Ukrainian: they go back to the model).</summary>
    internal static (SpeechAnalysisOutput? Output, IReadOnlyList<string> Errors) Check(string answer, int paragraphCount)
    {
        SpeechAnalysisOutput? output;
        try
        {
            output = JsonSerializer.Deserialize(answer, AnalysisJson.Compact.SpeechAnalysisOutput);
        }
        catch (JsonException e)
        {
            return (null, [$"не відповідає схемі: {e.Message}"]);
        }

        return output is null ? (null, ["порожня відповідь"]) : (output, OutputValidator.Validate(output, paragraphCount));
    }

    private ChatOptions Options(string userMessage, int runNo) => new()
    {
        Temperature = (float)settings.Temperature,
        Seed = settings.Seed + runNo - 1,
        Reasoning = new ReasoningOptions { Effort = settings.Think ? ReasoningEffort.Medium : ReasoningEffort.None },
        ResponseFormat = ChatResponseFormat.ForJsonSchema(prompt.Schema, "speech_analysis"),
        AdditionalProperties = new() { [OllamaChatClient.ContextSizeKey] = ContextSize(prompt.System, userMessage) },
    };

    private static int? Add(int? total, long? tokens) => tokens is null ? total : (total ?? 0) + checked((int)tokens.Value);

    private static int Elapsed(long started) => (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
}
