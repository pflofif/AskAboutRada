using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rada.Core.Pages;

/// <summary>
/// JSON of the pages, generated at compile time: snake_case names, and Cyrillic written as is
/// (escaped, it would triple the size of every Ukrainian string).
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(BillPage))]
[JsonSerializable(typeof(DeputyPage))]
[JsonSerializable(typeof(IReadOnlyList<BillSearchHit>))]
[JsonSerializable(typeof(IReadOnlyList<AnalysedBill>))]
[JsonSerializable(typeof(IReadOnlyList<DeputySearchHit>))]
[JsonSerializable(typeof(DeputyVoteList))]
[JsonSerializable(typeof(SpeechText))]
[JsonSerializable(typeof(SiteMeta))]
[JsonSerializable(typeof(SpeechAnalysisPage))]
public sealed partial class PagesJson : JsonSerializerContext
{
    /// <summary>Compact output, for storage and the API.</summary>
    public static PagesJson Compact { get; } = new(CreateOptions(indented: false));

    /// <summary>Indented output, for files people read (<c>bill --out</c>).</summary>
    public static PagesJson Indented { get; } = new(CreateOptions(indented: true));

    private static JsonSerializerOptions CreateOptions(bool indented) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = indented,
    };
}
