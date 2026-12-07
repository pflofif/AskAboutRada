using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rada.Data;
using Rada.Data.Alignment;
using Rada.Data.Analysis;
using Rada.Data.Debates;
using Rada.Data.Ingest;
using Rada.Data.Linking;
using Rada.Data.Migrations;
using Rada.Data.Pages;
using Rada.Data.Provenance;
using Rada.Data.Reports;
using Rada.Pipeline.Alignment;
using Rada.Pipeline.Analysis;
using Rada.Pipeline.Debates;
using Rada.Pipeline.Fetch;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;
using Rada.Pipeline.Pages;
using Rada.Pipeline.Reports;

namespace Rada.Pipeline;

/// <summary>
/// Builds a short-lived host for one CLI command: logging, OpenTelemetry (exported to the Aspire
/// dashboard when started from the AppHost), HTTP and, only for commands that need it, PostgreSQL.
/// </summary>
internal static partial class PipelineHost
{
    public const string DatabaseConnectionName = "rada";

    public const string OllamaClientName = "ollama";

    public static async Task<int> RunAsync(
        string command,
        bool needsDatabase,
        Func<IServiceProvider, CancellationToken, Task> run,
        CancellationToken cancellationToken)
    {
        // appsettings.json is read from the build output, so `dotnet run` works from any directory.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
        builder.AddServiceDefaults();
        builder.Services.AddSingleton(TimeProvider.System);

        // The default resilience policy (10 s per attempt, 30 s total) is too short for the 15 MB chronology archive.
        // RemoveAllResilienceHandlers is the supported way to override ServiceDefaults for one client, but still marked experimental.
#pragma warning disable EXTEXP0001
        builder.Services
            .AddHttpClient<RadaFetcher>(RadaFetcher.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllResilienceHandlers()
            .AddStandardResilienceHandler(options =>
            {
                options.AttemptTimeout.Timeout = TimeSpan.FromMinutes(5);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(10);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(20);
            });

        // Ollama: one answer about a long speech takes minutes on a laptop GPU. No retries: a failed call is recorded,
        // and the next run of `analyze` makes it again.
        builder.Services
            .AddHttpClient(OllamaClientName, client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["Llm:Ollama:Endpoint"] ?? "http://localhost:11434/");
                client.Timeout = TimeSpan.FromMinutes(15);
            })
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        builder.Services.AddSingleton<FetchStage>();

        if (needsDatabase)
        {
            builder.AddNpgsqlDataSource(DatabaseConnectionName);
            builder.Services.AddRadaDbContext();
            builder.Services.AddSingleton<DatabaseMigrator>();
            builder.Services.AddSingleton<ProvenanceStore>();
            builder.Services.AddSingleton<IngestedFiles>();
            builder.Services.AddSingleton<ParlaMintStore>();
            builder.Services.AddSingleton<OpenDataStore>();
            builder.Services.AddSingleton<IngestParlaMintStage>();
            builder.Services.AddSingleton<IngestRadaStage>();
            builder.Services.AddSingleton<LinkStore>();
            builder.Services.AddSingleton<LinkPersonsStage>();
            builder.Services.AddSingleton<AlignStore>();
            builder.Services.AddSingleton<AlignStage>();
            builder.Services.AddSingleton<DebatesStore>();
            builder.Services.AddSingleton<DebatesStage>();
            builder.Services.AddSingleton<ReportStore>();
            builder.Services.AddSingleton<QualityReportStage>();
            builder.Services.AddSingleton<MaterializeStore>();
            builder.Services.AddSingleton(services => new MaterializeStage(
                services.GetRequiredService<MaterializeStore>(), services.GetRequiredService<TimeProvider>(),
                services.GetRequiredService<ILogger<MaterializeStage>>(), AnalysisConfigurations.ForPages(builder.Configuration)));
            builder.Services.AddSingleton<GoldSampleStage>();
            builder.Services.AddSingleton<AnalysisStore>();
            builder.Services.AddSingleton<VerifyQuotesStage>();
            builder.Services.AddSingleton<AnalysisReviewStore>();
            builder.Services.AddSingleton<AnalysisReviewStage>();
            builder.Services.AddSingleton<AnalysisReportStage>();
        }

        using var host = builder.Build();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Rada.Pipeline");
        await host.StartAsync(cancellationToken);
        try
        {
            using var activity = PipelineInfo.ActivitySource.StartActivity($"pipeline {command}");
            await run(host.Services, cancellationToken);
            LogSucceeded(logger, command, PipelineInfo.Version);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogCancelled(logger, command);
            return 130;
        }
        catch (Exception exception)
        {
            LogFailed(logger, exception, command);
            return 1;
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Command '{Command}' succeeded (pipeline {Version})")]
    private static partial void LogSucceeded(ILogger logger, string command, string version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Command '{Command}' was cancelled")]
    private static partial void LogCancelled(ILogger logger, string command);

    [LoggerMessage(Level = LogLevel.Error, Message = "Command '{Command}' failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, string command);
}
