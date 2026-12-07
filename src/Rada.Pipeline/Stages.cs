using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rada.Analysis;
using Rada.Core.Pages;
using Rada.Data.Analysis;
using Rada.Data.Migrations.Legacy;
using Rada.Data.Provenance;
using Rada.Pipeline.Alignment;
using Rada.Pipeline.Analysis;
using Rada.Pipeline.Debates;
using Rada.Pipeline.Fetch;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;
using Rada.Pipeline.Pages;
using Rada.Pipeline.Reports;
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
        await services.GetRequiredService<LegacyMigrator>().ApplyAsync(LegacyMigrationCatalog.Load(), cancellationToken);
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

    public static Task AlignAsync(IServiceProvider services, DirectoryInfo dataDirectory, CancellationToken cancellationToken) =>
        RecordedAsync(services, "align",
            () => services.GetRequiredService<AlignStage>().RunAsync(ReviewCsv.DefaultDirectory(dataDirectory), cancellationToken), cancellationToken);

    public static Task DebatesAsync(IServiceProvider services, DirectoryInfo dataDirectory, CancellationToken cancellationToken) =>
        RecordedAsync(services, "debates",
            () => services.GetRequiredService<DebatesStage>().RunAsync(ReviewCsv.DefaultDirectory(dataDirectory), cancellationToken), cancellationToken);

    public static Task MaterializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        RecordedAsync(services, "materialize",
            () => services.GetRequiredService<MaterializeStage>().RunAsync(cancellationToken), cancellationToken);

    /// <summary><c>analyze</c>, then <c>verify-quotes</c> on what it recorded (also after a stop by a limit).</summary>
    public static async Task AnalyzeAsync(IServiceProvider services, AnalyzeRequest request, CancellationToken cancellationToken)
    {
        var http = services.GetRequiredService<IHttpClientFactory>().CreateClient(PipelineHost.OllamaClientName);
        using var chat = new OllamaChatClient(http, request.Model);
        var stage = new AnalyzeStage(services.GetRequiredService<AnalysisStore>(), chat, services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<ILogger<AnalyzeStage>>());
        await RecordedAsync(services, "analyze", () => stage.RunAsync(request, cancellationToken), cancellationToken);
        if (!request.DryRun)
        {
            await VerifyQuotesAsync(services, cancellationToken);
        }
    }

    public static Task VerifyQuotesAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        RecordedAsync(services, "verify-quotes",
            () => services.GetRequiredService<VerifyQuotesStage>().RunAsync(cancellationToken), cancellationToken);

    public static async Task ReportAsync(IServiceProvider services, DirectoryInfo dataDirectory, FileInfo output, CancellationToken cancellationToken)
    {
        using var activity = PipelineInfo.ActivitySource.StartActivity("report");
        await services.GetRequiredService<QualityReportStage>().RunAsync(output, ReviewCsv.DefaultDirectory(dataDirectory), cancellationToken);
    }

    /// <summary><c>analysis-report</c> for the pages' configuration or the model and temperature given.</summary>
    public static async Task AnalysisReportAsync(
        IServiceProvider services, string? model, double? temperature, DirectoryInfo output, CancellationToken cancellationToken)
    {
        using var activity = PipelineInfo.ActivitySource.StartActivity("analysis-report");
        var configuration = AnalysisConfigurations.Select(services.GetRequiredService<IConfiguration>(), model, temperature);
        await services.GetRequiredService<AnalysisReportStage>().RunAsync(configuration, output, cancellationToken);
    }

    /// <summary><c>export-review</c> for the pages' configuration or the model and temperature given.</summary>
    public static async Task ExportReviewAsync(
        IServiceProvider services, IReadOnlyCollection<string> families, string? model, double? temperature, DirectoryInfo output, bool blind,
        CancellationToken cancellationToken)
    {
        using var activity = PipelineInfo.ActivitySource.StartActivity("export-review");
        var configuration = AnalysisConfigurations.Select(services.GetRequiredService<IConfiguration>(), model, temperature);
        await services.GetRequiredService<AnalysisReviewStage>().RunAsync(configuration, families, output, cancellationToken, blind);
    }

    public static async Task BillAsync(IServiceProvider services, string number, FileInfo? output, CancellationToken cancellationToken)
    {
        var page = await services.GetRequiredService<MaterializeStage>().BuildBillAsync(number, cancellationToken);
        var json = JsonSerializer.Serialize(page, PagesJson.Indented.BillPage);
        if (output is null)
        {
            Console.Out.WriteLine(json);
        }
        else
        {
            output.Directory?.Create();
            await File.WriteAllTextAsync(output.FullName, json, cancellationToken);
        }
    }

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
