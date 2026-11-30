using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rada.Core.Mcp;

/// <summary>
/// JSON of the MCP answers, generated at compile time: compact, snake_case, absent fields left out, Cyrillic written as
/// is (escaped, every Ukrainian letter would take six bytes). The primitive types are listed because table rows hold
/// them as <see cref="object"/>.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(McpError))]
[JsonSerializable(typeof(BillSearchAnswer))]
[JsonSerializable(typeof(BillAnswer))]
[JsonSerializable(typeof(DebateAnswer))]
[JsonSerializable(typeof(VoteAnswer))]
[JsonSerializable(typeof(DeputySearchAnswer))]
[JsonSerializable(typeof(DeputyAnswer))]
[JsonSerializable(typeof(DeputyVotesAnswer))]
[JsonSerializable(typeof(SpeechSearchAnswer))]
[JsonSerializable(typeof(SpeechAnswer))]
[JsonSerializable(typeof(ConclusionsAnswer))]
[JsonSerializable(typeof(CoverageAnswer))]
[JsonSerializable(typeof(CheckAnswer))]
[JsonSerializable(typeof(IReadOnlyList<QuoteClaim>))]
[JsonSerializable(typeof(IReadOnlyList<VoteClaim>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(DateOnly))]
[JsonSerializable(typeof(DateTime))]
[JsonSerializable(typeof(string[]))]
public sealed partial class McpJson : JsonSerializerContext
{
    /// <summary>The context every answer is written with; its <see cref="JsonSerializerContext.Options"/> are bound to it.</summary>
    public static McpJson Answers { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
