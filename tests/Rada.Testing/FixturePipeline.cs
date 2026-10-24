using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data.Alignment;
using Rada.Data.Debates;
using Rada.Data.Ingest;
using Rada.Data.Linking;
using Rada.Data.Pages;
using Rada.Data.Provenance;
using Rada.Pipeline.Alignment;
using Rada.Pipeline.Debates;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;
using Rada.Pipeline.Pages;

namespace Rada.Testing;

/// <summary>Every database stage on tests/fixtures, in the order of <c>all</c> (without fetch and report).</summary>
public static class FixturePipeline
{
    /// <returns>The statistics of <c>materialize</c>.</returns>
    public static async Task<IReadOnlyDictionary<string, object>> RunAsync(NpgsqlDataSource database, DirectoryInfo review)
    {
        var files = new IngestedFiles(database);
        var provenance = new ProvenanceStore(database);
        await new IngestParlaMintStage(new ParlaMintStore(database), files, provenance, NullLogger<IngestParlaMintStage>.Instance)
            .RunAsync(Fixtures.Root, force: false, CancellationToken.None);
        await new IngestRadaStage(new OpenDataStore(database), files, provenance, NullLogger<IngestRadaStage>.Instance)
            .RunAsync(Fixtures.Root, review, force: false, CancellationToken.None);
        await new LinkPersonsStage(new LinkStore(database), NullLogger<LinkPersonsStage>.Instance).RunAsync(review, CancellationToken.None);
        await new AlignStage(new AlignStore(database), NullLogger<AlignStage>.Instance).RunAsync(review, CancellationToken.None);
        await new DebatesStage(new DebatesStore(database), NullLogger<DebatesStage>.Instance).RunAsync(review, CancellationToken.None);
        return await Materialize(database).RunAsync(CancellationToken.None);
    }

    public static MaterializeStage Materialize(NpgsqlDataSource database) =>
        new(new MaterializeStore(database), TimeProvider.System, NullLogger<MaterializeStage>.Instance);
}
