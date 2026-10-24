using Microsoft.Extensions.Logging;
using Rada.Core.ParlaMint;
using Rada.Data.Ingest;
using Rada.Data.Provenance;
using Rada.Pipeline.Fetch;
using Rada.Pipeline.Ingest.ParlaMint;

namespace Rada.Pipeline.Ingest;

/// <summary>
/// <c>ingest-parlamint</c>: the person and organisation registry, then every sitting whose file
/// changed since the last run (all of them with <c>--force</c>).
/// </summary>
public sealed partial class IngestParlaMintStage(
    ParlaMintStore store,
    IngestedFiles ingestedFiles,
    ProvenanceStore provenance,
    ILogger<IngestParlaMintStage> logger)
{
    private const string Source = "parlamint";

    public async Task<IReadOnlyDictionary<string, object>> RunAsync(DirectoryInfo dataDirectory, bool force, CancellationToken cancellationToken)
    {
        var manifest = await SourceFiles.RequireManifestAsync(dataDirectory, cancellationToken);
        var snapshot = manifest.ParlaMint
            ?? throw new InvalidOperationException("The manifest has no ParlaMint snapshot: put the corpus into data/parlamint and run `fetch`.");
        var snapshotId = await provenance.EnsureSnapshotAsync(Source, snapshot.Version, manifest.CreatedAt, DataManifest.Serialize(snapshot), cancellationToken);

        var root = Path.Combine(dataDirectory.FullName, Source);
        var ingested = force ? new Dictionary<string, string>() : await ingestedFiles.GetAsync(Source, cancellationToken);
        var stats = new Dictionary<string, object> { ["snapshot"] = snapshot.Version };

        var registryFiles = new List<SourceFile>();
        foreach (var name in new[] { "ParlaMint-UA-listPerson.xml", "ParlaMint-UA-listOrg.xml" })
        {
            registryFiles.Add(await SourceFiles.DescribeAsync(Source, dataDirectory, Path.Combine(root, name), cancellationToken));
        }

        if (registryFiles.Any(f => f.IsNew(ingested)))
        {
            var persons = RegistryReader.ReadPersons(Tei.Load(Path.Combine(root, "ParlaMint-UA-listPerson.xml")));
            var orgDocument = Tei.Load(Path.Combine(root, "ParlaMint-UA-listOrg.xml"));
            var orgs = RegistryReader.ReadOrgs(orgDocument);
            var dropped = await store.WriteRegistryAsync(persons, orgs, RegistryReader.ReadRelations(orgDocument), registryFiles, cancellationToken);
            LogRegistry(logger, persons.Count, orgs.Count, dropped);
            stats["persons"] = persons.Count;
            stats["orgs"] = orgs.Count;
            stats["affiliations_to_unknown_orgs"] = dropped;
        }

        var personIds = await store.ReadPersonIdsAsync(cancellationToken);
        int read = 0, skipped = 0, utterances = 0, segments = 0, unknownSpeakers = 0;
        var sittingFiles = Directory.EnumerateFiles(root, "ParlaMint-UA_*.xml", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        foreach (var path in sittingFiles)
        {
            var file = await SourceFiles.DescribeAsync(Source, dataDirectory, path, cancellationToken);
            if (!file.IsNew(ingested))
            {
                skipped++;
                continue;
            }

            var transcript = SittingReader.Read(path);
            var unknown = transcript.Utterances.Count(u => u.PersonId is not null && !personIds.Contains(u.PersonId));
            if (unknown > 0)
            {
                transcript = transcript with
                {
                    Utterances = [.. transcript.Utterances.Select(u => u.PersonId is not null && !personIds.Contains(u.PersonId) ? u with { PersonId = null } : u)],
                };
            }

            await store.WriteSittingAsync(transcript, snapshotId, file, cancellationToken);
            read++;
            utterances += transcript.Utterances.Count;
            segments += transcript.Utterances.Sum(u => u.Segments.Count);
            unknownSpeakers += unknown;
            if (read % 50 == 0)
            {
                LogProgress(logger, read, sittingFiles.Count - skipped);
            }
        }

        LogSittings(logger, read, skipped, utterances, segments, unknownSpeakers);
        stats["sittings_read"] = read;
        stats["sittings_unchanged"] = skipped;
        stats["utterances"] = utterances;
        stats["segments"] = segments;
        stats["speakers_not_in_registry"] = unknownSpeakers;
        return stats;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Registry: {Persons} persons, {Orgs} organisations; {Dropped} affiliations point at unknown organisations")]
    private static partial void LogRegistry(ILogger logger, int persons, int orgs, int dropped);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sittings: {Done} of {Total}")]
    private static partial void LogProgress(ILogger logger, int done, int total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sittings: {Read} read, {Skipped} unchanged; {Utterances} utterances, {Segments} paragraphs, {Unknown} speakers not in the registry")]
    private static partial void LogSittings(ILogger logger, int read, int skipped, int utterances, int segments, int unknown);
}
