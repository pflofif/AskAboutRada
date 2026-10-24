using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rada.Pipeline.Fetch;

/// <summary>
/// <c>data/manifest.json</c>: what data a build used. Every answer of the system references
/// the snapshot versions recorded here, so it can be reproduced on the same inputs.
/// </summary>
public sealed record DataManifest(
    DateTimeOffset CreatedAt,
    string PipelineVersion,
    RadaSnapshot Rada,
    [property: JsonPropertyName("parlamint")] ParlaMintSnapshot? ParlaMint)
{
    public const string FileName = "manifest.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>A manifest part as JSON in the manifest's own format, for <c>source_snapshots.manifest</c>.</summary>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static async Task<DataManifest?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<DataManifest>(stream, JsonOptions, cancellationToken);
    }

    /// <summary>Writes to a temporary file first so a failed write never leaves a truncated manifest.</summary>
    public async Task WriteAsync(string path, CancellationToken cancellationToken)
    {
        var temp = path + ".tmp";
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, this, JsonOptions, cancellationToken);
        }

        File.Move(temp, path, overwrite: true);
    }
}

public sealed record RadaSnapshot(string BaseUrl, string Version, IReadOnlyList<ManifestFile> Files);

public sealed record ManifestFile(
    string Path,
    string Url,
    long Size,
    string Sha256,
    DateTimeOffset FetchedAt,
    [property: JsonPropertyName("etag")] string? ETag,
    DateTimeOffset? LastModified);

public sealed record ParlaMintSnapshot(string? Edition, int FileCount, long TotalBytes, string Version);

public static class SnapshotVersion
{
    /// <summary>
    /// Short, order-independent fingerprint of a set of files: SHA-256 over sorted "path\tsha256" lines.
    /// Two snapshots with the same version have byte-identical contents.
    /// </summary>
    public static string Compute(IEnumerable<(string Path, string Sha256)> files)
    {
        var lines = files
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => $"{f.Path}\t{f.Sha256}\n");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines)));
        return Convert.ToHexStringLower(hash)[..16];
    }
}
