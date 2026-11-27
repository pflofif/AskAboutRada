using Rada.Pipeline.Reports;

namespace Rada.Pipeline.Tests.Reports;

public sealed class BilingualMarkdownTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("rada-bilingual-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Theory]
    [InlineData("data-quality.md", "data-quality.uk.md")]
    [InlineData("2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md", "2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.uk.md")]
    public void Ukrainian_version_sits_next_to_the_english_one(string english, string ukrainian) =>
        Assert.Equal(Path.Combine("reports", ukrainian), BilingualMarkdown.UkrainianPath(Path.Combine("reports", english)));

    [Fact]
    public async Task Each_language_gets_its_own_words_and_a_switch_to_the_other()
    {
        var md = new BilingualMarkdown();
        md.Line("# Data quality", "# Якість даних").Blank();
        md.Table([new("Measure", "Показник"), new("Value", "Значення")], [[new("sittings", "засідання"), "433"]]);
        var path = Path.Combine(_directory.FullName, "data-quality.md");

        await md.SaveAsync(path, CancellationToken.None);

        Assert.Equal(
            "**English** · [Українська](data-quality.uk.md)\n\n# Data quality\n\n| Measure | Value |\n|---|---|\n| sittings | 433 |\n\n",
            await File.ReadAllTextAsync(path));
        Assert.Equal(
            "[English](data-quality.md) · **Українська**\n\n# Якість даних\n\n| Показник | Значення |\n|---|---|\n| засідання | 433 |\n\n",
            await File.ReadAllTextAsync(BilingualMarkdown.UkrainianPath(path)));
    }

    [Fact]
    public async Task Data_in_a_table_cell_is_shared_and_cannot_break_the_table()
    {
        var md = new BilingualMarkdown();
        md.Table([new("Claim", "Твердження")], [["за | проти\nдругий рядок"]]);
        var path = Path.Combine(_directory.FullName, "report.md");

        await md.SaveAsync(path, CancellationToken.None);

        Assert.EndsWith("| за \\| проти другий рядок |\n\n", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        Assert.EndsWith("| за \\| проти другий рядок |\n\n", await File.ReadAllTextAsync(BilingualMarkdown.UkrainianPath(path)), StringComparison.Ordinal);
    }
}
