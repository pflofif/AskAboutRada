using Microsoft.Extensions.Configuration;
using Rada.Analysis;
using Rada.Pipeline.Analysis;

namespace Rada.Pipeline.Tests.Analysis;

/// <summary>Which analysis a command works with, and how its files are named.</summary>
public sealed class AnalysisConfigurationsTests
{
    [Fact]
    public void File_stem_names_the_prompt_the_model_and_the_temperature()
    {
        var configuration = AnalysisConfigurations.Ollama("qwen3:8b", new AnalysisSettings(0.7), PromptCatalog.SpeechAnalysisV1);

        Assert.Equal("speech-analysis-v1-qwen3-8b-t0.7", AnalysisConfigurations.FileStem(configuration));
    }

    [Fact]
    public void Without_a_model_or_a_temperature_a_command_takes_the_analysis_the_pages_show()
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Analysis:Pages:Temperature"] = "0" }).Build();

        Assert.Equal(AnalysisConfigurations.ForPages(settings), AnalysisConfigurations.Select(settings, null, null));
        Assert.Equal(AnalysisConfigurations.Ollama("qwen3:8b", new AnalysisSettings(0.7), PromptCatalog.Current),
            AnalysisConfigurations.Select(settings, null, 0.7));
        Assert.Equal(AnalysisConfigurations.Ollama("gemma4:e4b", new AnalysisSettings(0), PromptCatalog.Current),
            AnalysisConfigurations.Select(settings, "gemma4:e4b", null));
    }
}
