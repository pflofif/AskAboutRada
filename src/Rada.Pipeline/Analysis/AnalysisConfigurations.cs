using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Rada.Analysis;
using Rada.Data.Analysis;

namespace Rada.Pipeline.Analysis;

internal static partial class AnalysisConfigurations
{
    private const string OllamaPrefix = "ollama:";

    /// <summary>A local model in Ollama with the current prompt; the model is stored as ollama:&lt;name&gt;.</summary>
    public static AnalysisConfiguration Ollama(string model, AnalysisSettings settings, SpeechPrompt prompt) =>
        new(OllamaPrefix + model, prompt.Version, prompt.Hash, settings.Json, settings.Hash);

    /// <summary>
    /// The configuration whose analyses the pages show: <c>Analysis:Pages:Model</c> and <c>Analysis:Pages:Temperature</c>,
    /// by default qwen3:8b at 0.7, as the M3 set is run (k = 3).
    /// </summary>
    public static AnalysisConfiguration ForPages(IConfiguration configuration) => Ollama(
        configuration["Analysis:Pages:Model"] ?? "qwen3:8b",
        new AnalysisSettings(double.Parse(configuration["Analysis:Pages:Temperature"] ?? "0.7", CultureInfo.InvariantCulture)),
        PromptCatalog.Current);

    /// <summary>
    /// The pages' configuration with what a command overrides: a report or a review of another model or temperature.
    /// </summary>
    public static AnalysisConfiguration Select(IConfiguration configuration, string? model, double? temperature)
    {
        var pages = ForPages(configuration);
        return model is null && temperature is null
            ? pages
            : Ollama(model ?? pages.Model[OllamaPrefix.Length..], new AnalysisSettings(temperature ?? Temperature(pages)), PromptCatalog.Current);
    }

    /// <summary>The prompt, the model and the temperature as part of a file name: <c>speech-analysis-v2-qwen3-8b-t0.7</c>.</summary>
    public static string FileStem(AnalysisConfiguration configuration)
    {
        var prompt = (PromptCatalog.Find(configuration.PromptHash)?.Name ?? "prompt-" + configuration.PromptVersion).Replace('.', '-');
        var model = configuration.Model.StartsWith(OllamaPrefix, StringComparison.Ordinal) ? configuration.Model[OllamaPrefix.Length..] : configuration.Model;
        var temperature = Temperature(configuration).ToString(CultureInfo.InvariantCulture);
        return NotInFileName().Replace($"{prompt}-{model}-t{temperature}", "-");
    }

    public static double Temperature(AnalysisConfiguration configuration)
    {
        using var settings = JsonDocument.Parse(configuration.Settings);
        return settings.RootElement.GetProperty("temperature").GetDouble();
    }

    [GeneratedRegex("[^A-Za-z0-9.-]+")]
    private static partial Regex NotInFileName();
}
