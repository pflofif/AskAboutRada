using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Rada.Pipeline.Fetch;

namespace Rada.Pipeline.Tests.Fetch;

public sealed class RadaFetcherTests : IDisposable
{
    private readonly DirectoryInfo _radaDirectory = Directory.CreateTempSubdirectory("rada-fetch-");
    private readonly FakeRadaPortal _portal = new();

    private static readonly RadaFile Readme = new("ppz/readme.txt", "zal/ppz/skl9/readme.txt");
    private static readonly RadaFile Archive = new("ppz/chron-json.zip", "zal/ppz/skl9/chron-json.zip", Unzip: true);

    public void Dispose()
    {
        _portal.Dispose();
        _radaDirectory.Delete(recursive: true);
    }

    [Fact]
    public async Task Downloads_files_records_hashes_and_extracts_archives()
    {
        var readme = Encoding.UTF8.GetBytes("result - результат");
        var archive = Zip(("01072021.json", """{"date_agenda":"01.07.2021"}"""));
        _portal.Serve(Readme.UrlPath, readme, "\"r1\"");
        _portal.Serve(Archive.UrlPath, archive, "\"a1\"");

        var files = await Fetcher().FetchAsync(_radaDirectory, [Readme, Archive], Empty, CancellationToken.None);

        Assert.Equal(["ppz/readme.txt", "ppz/chron-json.zip"], files.Select(f => f.Path));
        Assert.Equal(Sha256(readme), files[0].Sha256);
        Assert.Equal(readme.Length, files[0].Size);
        Assert.Equal("\"r1\"", files[0].ETag);
        Assert.Equal("https://data.rada.gov.ua/ogd/zal/ppz/skl9/readme.txt", files[0].Url);
        Assert.Equal(readme, await File.ReadAllBytesAsync(Local(Readme.Path)));
        Assert.True(File.Exists(Local("ppz/chron-json/01072021.json")));
        Assert.False(File.Exists(Local(Readme.Path) + ".part"));
    }

    [Fact]
    public async Task Unchanged_file_is_revalidated_instead_of_downloaded_again()
    {
        _portal.Serve(Readme.UrlPath, Encoding.UTF8.GetBytes("v1"), "\"r1\"");
        var first = await Fetcher().FetchAsync(_radaDirectory, [Readme], Empty, CancellationToken.None);

        var previous = first.ToDictionary(f => f.Path);
        var second = await Fetcher().FetchAsync(_radaDirectory, [Readme], previous, CancellationToken.None);

        Assert.Same(first[0], second[0]);
        Assert.Equal(HttpStatusCode.NotModified, _portal.LastStatus);
    }

    [Fact]
    public async Task Changed_file_replaces_the_previous_copy()
    {
        _portal.Serve(Readme.UrlPath, Encoding.UTF8.GetBytes("v1"), "\"r1\"");
        var first = await Fetcher().FetchAsync(_radaDirectory, [Readme], Empty, CancellationToken.None);

        _portal.Serve(Readme.UrlPath, Encoding.UTF8.GetBytes("v2"), "\"r2\"");
        var second = await Fetcher().FetchAsync(_radaDirectory, [Readme], first.ToDictionary(f => f.Path), CancellationToken.None);

        Assert.NotEqual(first[0].Sha256, second[0].Sha256);
        Assert.Equal("v2", await File.ReadAllTextAsync(Local(Readme.Path)));
    }

    [Fact]
    public async Task Server_error_fails_the_fetch()
    {
        await Assert.ThrowsAsync<HttpRequestException>(
            () => Fetcher().FetchAsync(_radaDirectory, [Readme], Empty, CancellationToken.None));
    }

    private static readonly IReadOnlyDictionary<string, ManifestFile> Empty = new Dictionary<string, ManifestFile>();

    private RadaFetcher Fetcher() => new(new HttpClient(_portal, disposeHandler: false), TimeProvider.System, NullLogger<RadaFetcher>.Instance);

    private string Local(string path) => Path.Combine(_radaDirectory.FullName, path);

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>Serves files under /ogd/ and answers 304 when If-None-Match carries the current ETag.</summary>
    private sealed class FakeRadaPortal : HttpMessageHandler
    {
        private readonly Dictionary<string, (byte[] Body, string ETag)> _files = new(StringComparer.Ordinal);

        public HttpStatusCode? LastStatus { get; private set; }

        public void Serve(string urlPath, byte[] body, string etag) => _files["/ogd/" + urlPath] = (body, etag);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = Respond(request);
            LastStatus = response.StatusCode;
            return Task.FromResult(response);
        }

        private HttpResponseMessage Respond(HttpRequestMessage request)
        {
            if (!_files.TryGetValue(request.RequestUri!.AbsolutePath, out var file))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            if (request.Headers.IfNoneMatch.Any(tag => tag.Tag == file.ETag))
            {
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.Body) };
            response.Headers.ETag = EntityTagHeaderValue.Parse(file.ETag);
            return response;
        }
    }
}
