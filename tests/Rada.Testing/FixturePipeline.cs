using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Analysis;
using Rada.Data.Alignment;
using Rada.Data.Analysis;
using Rada.Data.Debates;
using Rada.Data.Ingest;
using Rada.Data.Linking;
using Rada.Data.Pages;
using Rada.Data.Provenance;
using Rada.Pipeline.Alignment;
using Rada.Pipeline.Analysis;
using Rada.Pipeline.Debates;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;
using Rada.Pipeline.Pages;

namespace Rada.Testing;

/// <summary>Every database stage on tests/fixtures, in the order of <c>all</c> (without fetch and report).</summary>
public static class FixturePipeline
{
    /// <summary>The model the fixtures are analysed with: <see cref="EchoChatClient"/>, as Ollama would be named.</summary>
    public const string EchoModel = "echo";

    /// <summary>The settings of the fixtures' analysis: one run at temperature 0.</summary>
    public static AnalysisSettings EchoSettings { get; } = new(0);

    /// <summary>The configuration of the fixtures' analysis, which their pages show when <c>analyse</c> is on.</summary>
    public static AnalysisConfiguration EchoAnalysis { get; } = new(
        "ollama:" + EchoModel, PromptCatalog.Current.Version, PromptCatalog.Current.Hash, EchoSettings.Json, EchoSettings.Hash);

    /// <param name="analyse">Analyse the speeches of 5599 with <see cref="EchoChatClient"/> and verify the quotes before the pages are built.</param>
    /// <returns>The statistics of <c>materialize</c>.</returns>
    public static async Task<IReadOnlyDictionary<string, object>> RunAsync(NpgsqlDataSource database, DirectoryInfo review, bool analyse = false)
    {
        var files = new IngestedFiles(database.Contexts());
        var provenance = new ProvenanceStore(database.Contexts());
        await new IngestParlaMintStage(new ParlaMintStore(database.Contexts()), files, provenance, NullLogger<IngestParlaMintStage>.Instance)
            .RunAsync(Fixtures.Root, force: false, CancellationToken.None);
        await new IngestRadaStage(new OpenDataStore(database.Contexts()), files, provenance, NullLogger<IngestRadaStage>.Instance)
            .RunAsync(Fixtures.Root, review, force: false, CancellationToken.None);
        await new LinkPersonsStage(new LinkStore(database.Contexts()), NullLogger<LinkPersonsStage>.Instance).RunAsync(review, CancellationToken.None);
        await new AlignStage(new AlignStore(database.Contexts()), NullLogger<AlignStage>.Instance).RunAsync(review, CancellationToken.None);
        await new DebatesStage(new DebatesStore(database.Contexts()), NullLogger<DebatesStage>.Instance).RunAsync(review, CancellationToken.None);
        if (analyse)
        {
            var store = new AnalysisStore(database.Contexts());
            using var model = new EchoChatClient();
            await new AnalyzeStage(store, model, TimeProvider.System, NullLogger<AnalyzeStage>.Instance)
                .RunAsync(new AnalyzeRequest(["5599"], EchoModel, EchoSettings, Runs: 1), CancellationToken.None);
            await new VerifyQuotesStage(store, NullLogger<VerifyQuotesStage>.Instance).RunAsync(CancellationToken.None);
        }

        return await Materialize(database, analyse ? EchoAnalysis : null).RunAsync(CancellationToken.None);
    }

    /// <param name="analysis">The configuration whose analyses the pages show; none when <c>null</c>.</param>
    public static MaterializeStage Materialize(NpgsqlDataSource database, AnalysisConfiguration? analysis = null) =>
        new(new MaterializeStore(database.Contexts()), TimeProvider.System, NullLogger<MaterializeStage>.Instance, analysis);
}
