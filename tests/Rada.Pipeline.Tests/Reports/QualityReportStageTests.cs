using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data.Provenance;
using Rada.Data.Reports;
using Rada.Pipeline.Reports;

namespace Rada.Pipeline.Tests.Reports;

/// <summary>The data-quality report over a database built from the fixtures by every stage.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class QualityReportStageTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource _database = null!;

    public async Task InitializeAsync()
    {
        _database = await postgres.CreateMigratedDatabaseAsync();
        var stats = await FixturePipeline.RunAsync(_database, _review, analyse: true);

        // The report reads stage statistics from pipeline_runs, as `materialize` records them through Stages.
        var provenance = new ProvenanceStore(_database.Contexts());
        var run = await provenance.StartRunAsync("materialize", PipelineInfo.Version, CancellationToken.None);
        await provenance.FinishRunAsync(run, succeeded: true, JsonSerializer.Serialize(stats), CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _review.Delete(recursive: true);
    }

    [Fact]
    public async Task Report_shows_faction_codes_against_membership_and_what_materialize_built()
    {
        var (english, ukrainian) = await ReportAsync();

        Assert.Contains("## Factions", english, StringComparison.Ordinal);
        Assert.Contains("| roll-call ids with memberships | 471 |", english, StringComparison.Ordinal);
        Assert.Contains("Faction code ≠ faction at the time of the vote", english, StringComparison.Ordinal);
        Assert.Contains("## Фракції", ukrainian, StringComparison.Ordinal);
        Assert.Contains("| ID голосування з членствами | 471 |", ukrainian, StringComparison.Ordinal);
        Assert.Contains("Код фракції ≠ фракція на момент голосування", ukrainian, StringComparison.Ordinal);
        foreach (var report in new[] { english, ukrainian })
        {
            Assert.Contains("| bill_pages | 33 |", report, StringComparison.Ordinal);
            Assert.Contains("| `faction_code_mismatches.csv` |", report, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Report_shows_the_calls_of_each_analysis_configuration()
    {
        var (english, ukrainian) = await ReportAsync();

        // The fixtures' analysis: one run of the stand-in at temperature 0 for every speech, all valid at the first try.
        Assert.Contains("## Speech analysis", english, StringComparison.Ordinal);
        Assert.Contains("## Аналіз промов", ukrainian, StringComparison.Ordinal);
        foreach (var report in new[] { english, ukrainian })
        {
            Assert.Matches(@"\| ollama:echo \| 2\.0\.0 \| 0 \| 1 \| (\d+) \| \1 \| 0 \| 0 \| 0 \| \d+ \| \d+\.\d % \|", report);
        }
    }

    [Fact]
    public async Task Both_languages_open_with_a_switch_and_carry_the_same_numbers()
    {
        var (english, ukrainian) = await ReportAsync();

        Assert.StartsWith("**English** · [Українська](../uk/data-quality.md)\n\n# Data quality\n", english, StringComparison.Ordinal);
        Assert.StartsWith("[English](../en/data-quality.md) · **Українська**\n\n# Якість даних\n", ukrainian, StringComparison.Ordinal);
        Assert.Equal(Numbers(english), Numbers(ukrainian));
        Assert.Contains("](web-performance.md)", english, StringComparison.Ordinal);
        Assert.Contains("](web-performance.md)", ukrainian, StringComparison.Ordinal);
        Assert.Contains("](../../../eval/reports/en/)", english, StringComparison.Ordinal);
        Assert.Contains("](../../../eval/reports/uk/)", ukrainian, StringComparison.Ordinal);
        // Below the switch, the English report has Cyrillic only in quoted data such as «(№5599) - за основу».
        Assert.DoesNotMatch("[А-Яа-яІіЇїЄєҐґ]", Regex.Replace(english.Split('\n', 2)[1], "«[^»]*»", ""));
    }

    private async Task<(string English, string Ukrainian)> ReportAsync()
    {
        var output = new FileInfo(Path.Combine(_review.FullName, "en", "data-quality.md"));
        await new QualityReportStage(new ReportStore(_database.Contexts()), TimeProvider.System, NullLogger<QualityReportStage>.Instance)
            .RunAsync(output, _review, CancellationToken.None);
        return (await File.ReadAllTextAsync(output.FullName), await File.ReadAllTextAsync(BilingualMarkdown.UkrainianPath(output.FullName)));
    }

    /// <summary>Every number of the report's tables, in order: the two languages share them.</summary>
    private static string[] Numbers(string report) =>
        [.. report.Split('\n').Where(l => l.StartsWith('|')).SelectMany(l => Regex.Matches(l, @"\d+(\.\d+)?").Select(m => m.Value))];
}
