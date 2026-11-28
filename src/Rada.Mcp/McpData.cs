using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using ModelContextProtocol.Protocol;
using Rada.Core.Bills;
using Rada.Core.Mcp;
using Rada.Core.Pages;
using Rada.Data.Mcp;
using Rada.Data.Pages;

namespace Rada.Mcp;

/// <summary>
/// The stored pages and facts the tools read, with what is worth keeping in memory: what the data covers (asked by
/// every answer) and the parsed pages of large families (parsing 2178's 3.4 MB takes about 100 ms). Pages change only
/// when the pipeline rebuilds them, and a rebuilt page has a new build time, so it is never served stale.
/// </summary>
public sealed class McpData(McpStore store, PagesStore pages, IMemoryCache cache)
{
    /// <summary>Bill pages at least this large are kept parsed.</summary>
    public const int CachedPageBytes = 256 * 1024;

    private static readonly TimeSpan InfoFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PagesFor = TimeSpan.FromMinutes(10);

    public McpStore Store => store;

    public PagesStore Pages => pages;

    public async Task<McpDataInfo> InfoAsync(CancellationToken cancellationToken) =>
        (await cache.GetOrCreateAsync("mcp:info", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = InfoFor;
            return await store.GetDataInfoAsync(cancellationToken);
        }))!;

    public async Task<(IReadOnlyDictionary<string, int> Counts, CoverageProjection.AnalysisCounts Analyses)> CountsAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync("mcp:counts", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = PagesFor;
            return await store.GetCountsAsync(cancellationToken);
        });

    /// <summary>The page of the family a number belongs to; any member's number finds it.</summary>
    public async Task<BillPage?> BillAsync(string number, CancellationToken cancellationToken) =>
        await store.FindBillPageAsync(number, cancellationToken) is { } key ? await PageAsync(key, cancellationToken) : null;

    /// <summary>The page of a family by its key.</summary>
    public Task<BillPage?> FamilyAsync(string familyKey, CancellationToken cancellationToken) => BillAsync(familyKey, cancellationToken);

    public async Task<DeputyPage?> DeputyAsync(int radaId, CancellationToken cancellationToken) =>
        await pages.GetDeputyPageAsync(radaId, cancellationToken) is { } stored
            ? JsonSerializer.Deserialize(stored.Json, PagesJson.Compact.DeputyPage)
            : null;

    /// <summary>"Not found" that says what the register knows of the number, if anything.</summary>
    public async Task<CallToolResult> BillNotFoundAsync(string number, McpDataInfo info, CancellationToken cancellationToken)
    {
        var normalized = BillQuery.Parse(number).Number ?? number;
        var registered = await store.GetRegisteredBillAsync(normalized, cancellationToken);
        var period = $"{McpDataInfo.Iso(info.VotesFrom)}…{McpDataInfo.Iso(info.VotesTo)}";
        return McpResults.Error(registered is null
            ? new McpError("not_found", $"No bill numbered {normalized} is in the data (9th convocation, {period}).", "search_bills(query) with words of the title")
            : new McpError("not_found", $"No debated or voted bill family contains {normalized}.", "search_bills(query) with words of the title finds related families",
                registered, $"It is registered, but had no plenary debate and no roll-call vote in {period}."));
    }

    private async Task<BillPage?> PageAsync(BillPageKey key, CancellationToken cancellationToken)
    {
        var cacheKey = $"mcp:bill:{key.FamilyKey}:{key.BuiltAt.UtcTicks}";
        if (cache.TryGetValue(cacheKey, out BillPage? cached))
        {
            return cached;
        }

        var json = await store.GetBillPayloadAsync(key.FamilyKey, cancellationToken);
        if (json is null)
        {
            return null;
        }

        var page = JsonSerializer.Deserialize(json, PagesJson.Compact.BillPage);
        if (page is not null && json.Length >= CachedPageBytes)
        {
            cache.Set(cacheKey, page, PagesFor);
        }

        return page;
    }
}
