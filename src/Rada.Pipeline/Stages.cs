using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Rada.Data.Migrations;
using Rada.Data.Provenance;
using Rada.Pipeline.Fetch;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;
using Rada.Pipeline.Review;

namespace Rada.Pipeline;

/// <summary>
/// Pipeline stages in execution order. Each one is idempotent and traced as its own span;
/// stages that touch the database are also recorded in <c>pipeline_runs</c> with their statistics.
/// </summary>
internal static class Stages
{
    public static async Task FetchAsync(IServiceProvider services, DirectoryInfo dataDirectory, CancellationToken cancellationToken)
    {
        using var activity = PipelineInfo.ActivitySource.StartActivity("fetch");
        await services.GetRequiredService<FetchStage>().RunAsync(dataDirectory, cancellationToken);
    }

    public static async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        using var activity = PipelineInfo.ActivitySource.StartActivity("migrate");
        await services.GetRequiredService<Migrator>().ApplyAsync(MigrationCatalog.Load(), cancellationToken);
    }

    public static Task IngestParlaMintAsync(IServiceProvider services, DirectoryInfo dataDirectory, bool force, CancellationToken cancellationToken) =>
        RecordedAsync(services, "ingest-parlamint",
            () => services.GetRequiredService<IngestParlaMintStage>().RunAsync(dataDirectory, force, cancellationToken), cancellationToken);

    public static Task IngestRadaAsync(IServiceProvider services, DirectoryInfo dataDirectory, bool force, CancellationToken cancellationToken) =>
        RecordedAsync(services, "ingest-rada",
            () => services.GetRequiredService<IngestRadaStage>().RunAsync(dataDirectory, ReviewCsv.DefaultDirectory(dataDirectory), force, cancellationToken), cancellationToken);

    public static Task LinkPersonsAsync(IServiceProvider services, DirectoryInfo dataDirectory, CancellationToken cancellationToken) =>
        RecordedAsync(services, "link-persons",
            () => services.GetRequiredService<LinkPersonsStage>().RunAsync(ReviewCsv.DefaultDirectory(dataDirectory), cancellationToken), cancellationToken);

    private static async Task RecordedAsync(
        IServiceProvider services,
        string stage,
        Func<Task<IReadOnlyDictionary<string, object>>> run,
        CancellationToken cancellationToken)
    {
        using var activity = PipelineInfo.ActivitySource.StartActivity(stage);
        var provenance = services.GetRequiredService<ProvenanceStore>();
        var runId = await provenance.StartRunAsync(stage, PipelineInfo.Version, cancellationToken);
        try
        {
            var stats = await run();
            await provenance.FinishRunAsync(runId, succeeded: true, JsonSerializer.Serialize(stats), cancellationToken);
        }
        catch
        {
            await provenance.FinishRunAsync(runId, succeeded: false, "{}", CancellationToken.None);
            throw;
        }
    }
}
