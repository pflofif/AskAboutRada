using System.Globalization;
using Microsoft.Extensions.Configuration;
using Rada.Analysis;
using Rada.Data.Analysis;

namespace Rada.Pipeline.Analysis;

internal static class AnalysisConfigurations
{
    /// <summary>A local model in Ollama with the current prompt; the model is stored as ollama:&lt;name&gt;.</summary>
    public static AnalysisConfiguration Ollama(string model, AnalysisSettings settings, SpeechPrompt prompt) =>
        new("ollama:" + model, prompt.Version, prompt.Hash, settings.Json, settings.Hash);

    /// <summary>
    /// The configuration whose analyses the pages show: <c>Analysis:Pages:Model</c> and <c>Analysis:Pages:Temperature</c>,
    /// by default qwen3:8b at 0.7, as the M3 set is run (k = 3).
    /// </summary>
    public static AnalysisConfiguration ForPages(IConfiguration configuration) => Ollama(
        configuration["Analysis:Pages:Model"] ?? "qwen3:8b",
        new AnalysisSettings(double.Parse(configuration["Analysis:Pages:Temperature"] ?? "0.7", CultureInfo.InvariantCulture)),
        PromptCatalog.SpeechAnalysisV1);
}
