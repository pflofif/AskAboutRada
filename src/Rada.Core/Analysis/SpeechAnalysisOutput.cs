using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Rada.Core.Analysis;

// The model's output (design M3 §6). The order of properties is the order of generation:
// arguments and the rationale come before the label, so the verdict follows the reading.

public sealed record SpeechAnalysisOutput(IReadOnlyList<ArgumentOutput> Arguments, StanceOutput Stance);

public sealed record ArgumentOutput(string Claim, ArgumentPolarity Polarity, QuoteOutput Quote);

public sealed record QuoteOutput(string Paragraph, string Text);

public sealed record StanceOutput(string Rationale, IReadOnlyList<string> Evidence, StanceTarget Target, StanceLabel Label);

[JsonConverter(typeof(JsonStringEnumConverter<StanceLabel>))]
public enum StanceLabel
{
    [JsonStringEnumMemberName("pro")] Pro,
    [JsonStringEnumMemberName("con")] Con,
    [JsonStringEnumMemberName("conditional")] Conditional,
    [JsonStringEnumMemberName("neutral")] Neutral,
    [JsonStringEnumMemberName("unclear")] Unclear,
}

/// <summary>Bill: the speech is about the subject of the stance, whatever it is (a bill, the law, an amendment); the code knows which.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StanceTarget>))]
public enum StanceTarget
{
    [JsonStringEnumMemberName("bill")] Bill,
    [JsonStringEnumMemberName("procedure")] Procedure,
    [JsonStringEnumMemberName("other_bill")] OtherBill,
}

[JsonConverter(typeof(JsonStringEnumConverter<ArgumentPolarity>))]
public enum ArgumentPolarity
{
    [JsonStringEnumMemberName("pro")] Pro,
    [JsonStringEnumMemberName("con")] Con,
    [JsonStringEnumMemberName("neutral")] Neutral,
}

/// <summary>
/// JSON of the model's output: snake_case, Cyrillic as is. A missing or null field the types require is an error,
/// not a null: such an output goes back to the model like any other invalid one.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(SpeechAnalysisOutput))]
public sealed partial class AnalysisJson : JsonSerializerContext
{
    public static AnalysisJson Compact { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    });
}

/// <summary>
/// Checks the schema cannot express (design M3 §6): cited paragraphs exist, at most three arguments, lengths.
/// The messages are Ukrainian: they go back to the model in the one repair attempt.
/// </summary>
public static partial class OutputValidator
{
    public const int MaxArguments = 3;
    public const int MaxClaimLength = 200;
    public const int MaxRationaleLength = 300;

    public static IReadOnlyList<string> Validate(SpeechAnalysisOutput output, int paragraphCount)
    {
        var errors = new List<string>();
        if (output.Stance is null || output.Arguments is null)
        {
            errors.Add("потрібні поля stance (об'єкт) і arguments (масив)");
            return errors;
        }

        if ((output.Stance.Rationale?.Length ?? 0) > MaxRationaleLength)
        {
            errors.Add($"stance.rationale довше за {MaxRationaleLength} символів");
        }

        foreach (var paragraph in output.Stance.Evidence ?? [])
        {
            if (!Exists(paragraph, paragraphCount))
            {
                errors.Add($"stance.evidence: абзацу {paragraph} немає");
            }
        }

        if (output.Arguments.Count > MaxArguments)
        {
            errors.Add($"більше {MaxArguments} аргументів");
        }

        for (var i = 0; i < output.Arguments.Count; i++)
        {
            var argument = output.Arguments[i];
            if ((argument.Claim?.Length ?? 0) > MaxClaimLength)
            {
                errors.Add($"arguments[{i}].claim довше за {MaxClaimLength} символів");
            }

            if (!Exists(argument.Quote?.Paragraph, paragraphCount))
            {
                errors.Add($"arguments[{i}].quote.paragraph: абзацу {argument.Quote?.Paragraph} немає");
            }
        }

        return errors;
    }

    public static bool Exists(string? paragraph, int paragraphCount) => ParagraphIndex(paragraph, paragraphCount) is not null;

    /// <summary>The index of a paragraph cited as p1 … pN, as the input numbers them; null if there is no such paragraph.</summary>
    public static int? ParagraphIndex(string? paragraph, int paragraphCount)
    {
        var match = paragraph is null ? Match.Empty : ParagraphId().Match(paragraph);
        return match.Success && int.TryParse(match.Groups[1].ValueSpan, out var n) && n <= paragraphCount ? n - 1 : null;
    }

    [GeneratedRegex(@"^p([1-9]\d{0,3})$")]
    private static partial Regex ParagraphId();
}
