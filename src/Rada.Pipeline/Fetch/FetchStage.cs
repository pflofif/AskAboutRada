using Microsoft.Extensions.Logging;

namespace Rada.Pipeline.Fetch;

/// <summary>
/// <c>fetch</c>: downloads Rada open data into <c>data/rada/</c>, fingerprints <c>data/parlamint/</c>
/// and writes <c>data/manifest.json</c>.
/// </summary>
public sealed partial class FetchStage(RadaFetcher fetcher, TimeProvider time, ILogger<FetchStage> logger)
{
    public async Task<DataManifest> RunAsync(DirectoryInfo dataDirectory, CancellationToken cancellationToken)
    {
        dataDirectory.Create();
        var manifestPath = Path.Combine(dataDirectory.FullName, DataManifest.FileName);
        var previous = await DataManifest.ReadAsync(manifestPath, cancellationToken);
        var previousFiles = previous?.Rada.Files.ToDictionary(f => f.Path, StringComparer.Ordinal)
            ?? new Dictionary<string, ManifestFile>(StringComparer.Ordinal);

        var radaDirectory = new DirectoryInfo(Path.Combine(dataDirectory.FullName, "rada"));
        var files = await fetcher.FetchAsync(radaDirectory, RadaOpenDataCatalog.Files, previousFiles, cancellationToken);
        var rada = new RadaSnapshot(
            RadaOpenDataCatalog.BaseUri.ToString(),
            SnapshotVersion.Compute(files.Select(f => (f.Path, f.Sha256))),
            files);

        var parlaMintDirectory = new DirectoryInfo(Path.Combine(dataDirectory.FullName, "parlamint"));
        var parlaMint = await ParlaMintSnapshotReader.ReadAsync(parlaMintDirectory, cancellationToken);
        if (parlaMint is null)
        {
            LogParlaMintMissing(logger, parlaMintDirectory.FullName);
        }

        var manifest = new DataManifest(time.GetUtcNow(), PipelineInfo.Version, rada, parlaMint);
        await manifest.WriteAsync(manifestPath, cancellationToken);

        LogManifestWritten(logger, manifestPath, rada.Version, parlaMint?.Version ?? "missing");
        return manifest;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ParlaMint corpus not found at {Path}; the manifest will not include it")]
    private static partial void LogParlaMintMissing(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote {Path}: rada {RadaVersion}, parlamint {ParlaMintVersion}")]
    private static partial void LogManifestWritten(ILogger logger, string path, string radaVersion, string parlaMintVersion);
}
