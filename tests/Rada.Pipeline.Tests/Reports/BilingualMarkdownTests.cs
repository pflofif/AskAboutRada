using Rada.Pipeline.Reports;

namespace Rada.Pipeline.Tests.Reports;

public sealed class BilingualMarkdownTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("rada-bilingual-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Theory]
    [InlineData("docs/en/reports", "data-quality.md", "docs/uk/reports")]
    [InlineData("eval/reports/en", "2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md", "eval/reports/uk")]
    public void Ukrainian_version_has_the_same_path_under_the_sibling_uk_folder(string englishFolder, string name, string ukrainianFolder) =>
        Assert.Equal(
            Path.Combine([.. ukrainianFolder.Split('/'), name]),
            BilingualMarkdown.UkrainianPath(Path.Combine([.. englishFolder.Split('/'), name])));

    [Theory]
    [InlineData("docs/reports/data-quality.md")]
    [InlineData("data-quality.md")]
    public void An_english_document_outside_an_en_folder_is_refused(string englishPath) =>
        Assert.Throws<ArgumentException>(() => BilingualMarkdown.UkrainianPath(Path.Combine(englishPath.Split('/'))));

    [Fact]
    public async Task The_switch_climbs_as_many_folders_as_the_document_sits_below_en()
    {
        var path = Path.Combine(_directory.FullName, "docs", "en", "reports", "data-quality.md");

        await new BilingualMarkdown().Line("# Data quality", "# Якість даних").SaveAsync(path, CancellationToken.None);

        Assert.StartsWith("**English** · [Українська](../../uk/reports/data-quality.md)\n", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        Assert.StartsWith(
            "[English](../../en/reports/data-quality.md) · **Українська**\n",
            await File.ReadAllTextAsync(Path.Combine(_directory.FullName, "docs", "uk", "reports", "data-quality.md")),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_language_gets_its_own_words_and_a_switch_to_the_other()
    {
        var md = new BilingualMarkdown();
        md.Line("# Data quality", "# Якість даних").Blank();
        md.Table([new("Measure", "Показник"), new("Value", "Значення")], [[new("sittings", "засідання"), "433"]]);
        var path = Path.Combine(_directory.FullName, "en", "data-quality.md");

        await md.SaveAsync(path, CancellationToken.None);

        Assert.Equal(
            "**English** · [Українська](../uk/data-quality.md)\n\n# Data quality\n\n| Measure | Value |\n|---|---|\n| sittings | 433 |\n\n",
            await File.ReadAllTextAsync(path));
        Assert.Equal(
            "[English](../en/data-quality.md) · **Українська**\n\n# Якість даних\n\n| Показник | Значення |\n|---|---|\n| засідання | 433 |\n\n",
            await File.ReadAllTextAsync(Path.Combine(_directory.FullName, "uk", "data-quality.md")));
    }

    [Fact]
    public async Task Data_in_a_table_cell_is_shared_and_cannot_break_the_table()
    {
        var md = new BilingualMarkdown();
        md.Table([new("Claim", "Твердження")], [["за | проти\nдругий рядок"]]);
        var path = Path.Combine(_directory.FullName, "en", "report.md");

        await md.SaveAsync(path, CancellationToken.None);

        Assert.EndsWith("| за \\| проти другий рядок |\n\n", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        Assert.EndsWith("| за \\| проти другий рядок |\n\n", await File.ReadAllTextAsync(BilingualMarkdown.UkrainianPath(path)), StringComparison.Ordinal);
    }
}
