using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rada.Analysis;

/// <summary>How the model is asked. Run n of a speech gets the seed <see cref="Seed"/> + n − 1.</summary>
/// <param name="Think">Off: qwen3's thinking is slower and did not help on the spike's sample.</param>
public sealed record AnalysisSettings(double Temperature, bool Think = false, int Seed = 42)
{
    /// <summary>The settings as stored with every run.</summary>
    [JsonIgnore]
    public string Json => JsonSerializer.Serialize(this, AnalysisSettingsJson.Default.AnalysisSettings);

    [JsonIgnore]
    public string Hash => SpeechPrompt.Sha256(Json);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(AnalysisSettings))]
internal sealed partial class AnalysisSettingsJson : JsonSerializerContext;
