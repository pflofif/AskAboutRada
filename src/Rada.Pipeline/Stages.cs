using Microsoft.Extensions.DependencyInjection;
using Rada.Data.Migrations;
using Rada.Pipeline.Fetch;

namespace Rada.Pipeline;

/// <summary>Pipeline stages in execution order. Each one is idempotent and traced as its own span.</summary>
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
}
