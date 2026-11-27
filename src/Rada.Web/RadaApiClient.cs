using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Caching.Memory;
using Rada.Core.Pages;

namespace Rada.Web;

/// <summary>The read-only API (Rada.Api). Pages are deserialised into the same records the pipeline stored.</summary>
public sealed class RadaApiClient(HttpClient http, IMemoryCache cache)
{
    /// <summary>
    /// Bill pages at least this large (8 families, the largest 3.4 MB) are kept parsed for a while:
    /// their debates are separate pages, and parsing the family each time would take 100 ms. Pages
    /// change only when the pipeline rebuilds them.
    /// </summary>
    public const long CachedPageBytes = 512 * 1024;

    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(10);

    public async Task<BillPage?> GetBillAsync(string number, CancellationToken cancellationToken)
    {
        var key = "bill:" + number;
        if (cache.TryGetValue(key, out BillPage? cached))
        {
            return cached;
        }

        var (page, bytes) = await GetSizedAsync($"api/bills/{Uri.EscapeDataString(number)}", PagesJson.Compact.BillPage, cancellationToken);
        if (page is not null && bytes >= CachedPageBytes)
        {
            cache.Set(key, page, CacheFor);
        }

        return page;
    }

    public Task<IReadOnlyList<BillSearchHit>?> SearchBillsAsync(string? query, int limit, CancellationToken cancellationToken) =>
        GetAsync($"api/bills?query={Uri.EscapeDataString(query ?? "")}&limit={limit}", PagesJson.Compact.IReadOnlyListBillSearchHit, cancellationToken);

    /// <summary>
    /// The families the model read, for the home page. Counting their votes parses their pages (25 ms on the full
    /// data), and the list changes only when the pipeline rebuilds the pages, so it is kept for a while.
    /// </summary>
    public async Task<IReadOnlyList<AnalysedBill>?> GetAnalysedBillsAsync(int limit, CancellationToken cancellationToken)
    {
        var key = "analysed-bills:" + limit;
        if (cache.TryGetValue(key, out IReadOnlyList<AnalysedBill>? cached))
        {
            return cached;
        }

        var bills = await GetAsync($"api/analysed-bills?limit={limit}", PagesJson.Compact.IReadOnlyListAnalysedBill, cancellationToken);
        if (bills is not null)
        {
            cache.Set(key, bills, CacheFor);
        }

        return bills;
    }

    public Task<DeputyPage?> GetDeputyAsync(int radaId, CancellationToken cancellationToken) =>
        GetAsync($"api/deputies/{radaId}", PagesJson.Compact.DeputyPage, cancellationToken);

    public Task<IReadOnlyList<DeputySearchHit>?> SearchDeputiesAsync(string? query, int limit, CancellationToken cancellationToken) =>
        GetAsync($"api/deputies?query={Uri.EscapeDataString(query ?? "")}&limit={limit}", PagesJson.Compact.IReadOnlyListDeputySearchHit, cancellationToken);

    public Task<DeputyVoteList?> GetDeputyVotesAsync(int radaId, bool keyOnly, bool deviationsOnly, int page, CancellationToken cancellationToken) =>
        GetAsync($"api/deputies/{radaId}/votes?votes={(keyOnly ? "key" : "all")}&deviations={(deviationsOnly ? "true" : "false")}&page={page}&size=50",
            PagesJson.Compact.DeputyVoteList, cancellationToken);

    public Task<SpeechText?> GetSpeechAsync(string speechId, CancellationToken cancellationToken) =>
        GetAsync($"api/speeches/{Uri.EscapeDataString(speechId)}", PagesJson.Compact.SpeechText, cancellationToken);

    public Task<SiteMeta?> GetMetaAsync(CancellationToken cancellationToken) => GetAsync("api/meta", PagesJson.Compact.SiteMeta, cancellationToken);

    private async Task<T?> GetAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken cancellationToken) where T : class =>
        (await GetSizedAsync(path, type, cancellationToken)).Value;

    /// <summary>The resource, or <c>null</c> when the API has none (404), and its size in bytes.</summary>
    private async Task<(T? Value, long Bytes)> GetSizedAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken cancellationToken) where T : class
    {
        using var response = await http.GetAsync(new Uri(path, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return (null, 0);
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return (await JsonSerializer.DeserializeAsync(stream, type, cancellationToken), response.Content.Headers.ContentLength ?? 0);
    }
}
