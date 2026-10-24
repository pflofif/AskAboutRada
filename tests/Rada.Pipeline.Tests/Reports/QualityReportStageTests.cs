using System.Text.Json;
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
        var stats = await FixturePipeline.RunAsync(_database, _review);

        // The report reads stage statistics from pipeline_runs, as `materialize` records them through Stages.
        var provenance = new ProvenanceStore(_database);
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
        var output = new FileInfo(Path.Combine(_review.FullName, "data-quality.md"));

        await new QualityReportStage(new ReportStore(_database), TimeProvider.System, NullLogger<QualityReportStage>.Instance)
            .RunAsync(output, _review, CancellationToken.None);

        var report = await File.ReadAllTextAsync(output.FullName);
        Assert.Contains("## Фракції", report, StringComparison.Ordinal);
        Assert.Contains("| ID голосування з членствами | 471 |", report, StringComparison.Ordinal);
        Assert.Contains("Код фракції ≠ фракція на момент голосування", report, StringComparison.Ordinal);
        Assert.Contains("## Сторінки", report, StringComparison.Ordinal);
        Assert.Contains("| bill_pages | 33 |", report, StringComparison.Ordinal);
        Assert.Contains("| `faction_code_mismatches.csv` |", report, StringComparison.Ordinal);
    }
}
