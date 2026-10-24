using System.Security.Cryptography;
using Rada.Data.Ingest;
using Rada.Pipeline.Fetch;

namespace Rada.Pipeline.Ingest;

internal static class SourceFiles
{
    /// <summary>A file under the data directory with its SHA-256; the path is relative, with forward slashes.</summary>
    public static async Task<SourceFile> DescribeAsync(string source, DirectoryInfo dataDirectory, string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        var relative = Path.GetRelativePath(dataDirectory.FullName, path).Replace('\\', '/');
        return new SourceFile(source, relative, Convert.ToHexStringLower(hash));
    }

    public static bool IsNew(this SourceFile file, IReadOnlyDictionary<string, string> ingested) =>
        !ingested.TryGetValue(file.Path, out var sha256) || !string.Equals(sha256, file.Sha256, StringComparison.Ordinal);

    public static async Task<DataManifest> RequireManifestAsync(DirectoryInfo dataDirectory, CancellationToken cancellationToken) =>
        await DataManifest.ReadAsync(Path.Combine(dataDirectory.FullName, DataManifest.FileName), cancellationToken)
        ?? throw new InvalidOperationException($"{DataManifest.FileName} not found in {dataDirectory.FullName}: run `fetch` first.");
}
