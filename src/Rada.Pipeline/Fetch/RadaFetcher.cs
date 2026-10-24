using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Rada.Pipeline.Fetch;

/// <summary>
/// Downloads Rada open data files. A file that has not changed since the previous manifest
/// (ETag / Last-Modified) is not downloaded again.
/// </summary>
public sealed partial class RadaFetcher(HttpClient http, TimeProvider time, ILogger<RadaFetcher> logger)
{
    public const string HttpClientName = "rada-open-data";

    public async Task<IReadOnlyList<ManifestFile>> FetchAsync(
        DirectoryInfo radaDirectory,
        IReadOnlyList<RadaFile> files,
        IReadOnlyDictionary<string, ManifestFile> previous,
        CancellationToken cancellationToken)
    {
        var fetched = new List<ManifestFile>(files.Count);
        foreach (var file in files)
        {
            fetched.Add(await FetchOneAsync(radaDirectory, file, previous.GetValueOrDefault(file.Path), cancellationToken));
        }

        return fetched;
    }

    private async Task<ManifestFile> FetchOneAsync(
        DirectoryInfo radaDirectory, RadaFile file, ManifestFile? previous, CancellationToken cancellationToken)
    {
        var target = Path.GetFullPath(Path.Combine(radaDirectory.FullName, file.Path));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var url = new Uri(RadaOpenDataCatalog.BaseUri, file.UrlPath);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        var canRevalidate = previous is not null && File.Exists(target);
        if (canRevalidate)
        {
            if (previous!.ETag is { } etag && EntityTagHeaderValue.TryParse(etag, out var parsedTag))
            {
                request.Headers.IfNoneMatch.Add(parsedTag);
            }

            request.Headers.IfModifiedSince = previous.LastModified;
        }

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (canRevalidate && response.StatusCode == HttpStatusCode.NotModified)
        {
            if (file.Unzip && !Directory.Exists(ExtractDirectory(target)))
            {
                Extract(target);
            }

            LogNotModified(logger, file.Path);
            return previous!;
        }

        response.EnsureSuccessStatusCode();

        var (size, sha256) = await DownloadAsync(response, target, cancellationToken);
        if (file.Unzip)
        {
            Extract(target);
        }

        LogDownloaded(logger, file.Path, size);
        return new ManifestFile(
            file.Path,
            url.ToString(),
            size,
            sha256,
            time.GetUtcNow(),
            response.Headers.ETag?.ToString(),
            response.Content.Headers.LastModified);
    }

    private static async Task<(long Size, string Sha256)> DownloadAsync(
        HttpResponseMessage response, string target, CancellationToken cancellationToken)
    {
        var temp = target + ".part";
        long size = 0;
        string sha256;
        await using (var output = File.Create(temp))
        await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                size += read;
            }

            sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        File.Move(temp, target, overwrite: true);
        return (size, sha256);
    }

    private static string ExtractDirectory(string zipPath) => zipPath[..^".zip".Length];

    /// <summary>Re-extracts into a clean folder; <see cref="ZipFile"/> rejects entries that escape it.</summary>
    private static void Extract(string zipPath)
    {
        var directory = ExtractDirectory(zipPath);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        ZipFile.ExtractToDirectory(zipPath, directory);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Downloaded {Path} ({Size} bytes)")]
    private static partial void LogDownloaded(ILogger logger, string path, long size);

    [LoggerMessage(Level = LogLevel.Information, Message = "Not modified: {Path}")]
    private static partial void LogNotModified(ILogger logger, string path);
}
