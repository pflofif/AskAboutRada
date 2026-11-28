using Microsoft.AspNetCore.Http.HttpResults;
using Rada.Core.Bills;
using Rada.Core.Pages;
using Rada.Data.Pages;

namespace Rada.Api;

/// <summary>
/// The read-only API (docs/en/api.md): stored pages are served as they are, with an ETag from their
/// build time; search, a deputy's votes, speeches and the site's provenance are read on request.
/// </summary>
internal static class ApiEndpoints
{
    private const int MaxSearchResults = 5000;
    private const int MaxVotesPerPage = 200;

    public static IEndpointRouteBuilder MapRadaApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/bills", SearchBillsAsync)
            .WithSummary("Bill families with a page, by registration number or title words; without a query, the latest debated first.");
        api.MapGet("/bills/{**number}", GetBillAsync)
            .WithSummary("The page of the family a registration number belongs to (5599, 5599-1, 5599/П, 5599-П3 …).");
        api.MapGet("/analysed-bills", GetAnalysedBillsAsync)
            .WithSummary("Bill families whose speeches the language model read, the most analysed first, with the counts of their pages.");
        api.MapGet("/deputies", SearchDeputiesAsync)
            .WithSummary("Deputies by any name they carried; without a query, all of them by name.");
        api.MapGet("/deputies/{radaId:int}", GetDeputyAsync)
            .WithSummary("The page of a deputy by roll-call id; an older id of a deputy who changed surname finds it too.");
        api.MapGet("/deputies/{radaId:int}/votes", GetDeputyVotesAsync)
            .WithSummary("A deputy's votes, newest first: votes=all|key, deviations=true for votes against the faction majority.");
        api.MapGet("/speeches/{speechId}", GetSpeechAsync)
            .WithSummary("A speech in full, paragraph by paragraph, as the transcript has it.");
        api.MapGet("/meta", GetMetaAsync)
            .WithSummary("Pipeline version, data snapshots and coverage of the pages.");

        return app;
    }

    private static async Task<JsonHttpResult<IReadOnlyList<BillSearchHit>>> SearchBillsAsync(
        PagesStore store, string? query, int? limit, CancellationToken cancellationToken) =>
        TypedResults.Json(
            await store.SearchBillsAsync(BillQuery.Parse(query), Math.Clamp(limit ?? 20, 1, MaxSearchResults), cancellationToken),
            PagesJson.Compact.IReadOnlyListBillSearchHit);

    private static async Task<IResult> GetBillAsync(PagesStore store, HttpContext http, string number, CancellationToken cancellationToken)
    {
        var query = BillQuery.Parse(Uri.UnescapeDataString(number));
        var page = query.Number is null ? null : await store.GetBillPageAsync(query.Number, cancellationToken);
        return page is null ? NotFound($"No page for bill {number}.") : Stored(http, page);
    }

    private static async Task<JsonHttpResult<IReadOnlyList<AnalysedBill>>> GetAnalysedBillsAsync(
        PagesStore store, int? limit, CancellationToken cancellationToken) =>
        TypedResults.Json(
            await store.GetAnalysedBillsAsync(Math.Clamp(limit ?? 20, 1, MaxSearchResults), cancellationToken),
            PagesJson.Compact.IReadOnlyListAnalysedBill);

    private static async Task<JsonHttpResult<IReadOnlyList<DeputySearchHit>>> SearchDeputiesAsync(
        PagesStore store, string? query, int? limit, CancellationToken cancellationToken) =>
        TypedResults.Json(
            await store.SearchDeputiesAsync(query ?? "", Math.Clamp(limit ?? 20, 1, MaxSearchResults), cancellationToken),
            PagesJson.Compact.IReadOnlyListDeputySearchHit);

    private static async Task<IResult> GetDeputyAsync(PagesStore store, HttpContext http, int radaId, CancellationToken cancellationToken) =>
        await store.GetDeputyPageAsync(radaId, cancellationToken) is { } page ? Stored(http, page) : NotFound($"No deputy with roll-call id {radaId}.");

    private static async Task<IResult> GetDeputyVotesAsync(
        PagesStore store, int radaId, string? votes, bool? deviations, int? page, int? size, CancellationToken cancellationToken)
    {
        if (votes is not (null or "all" or "key"))
        {
            return TypedResults.Problem("votes must be all or key.", statusCode: StatusCodes.Status400BadRequest);
        }

        var list = await store.GetDeputyVotesAsync(
            radaId, new VoteFilter(KeyOnly: votes == "key", DeviationsOnly: deviations == true),
            Math.Max(page ?? 1, 1), Math.Clamp(size ?? 50, 1, MaxVotesPerPage), cancellationToken);
        return list is null ? NotFound($"No deputy with roll-call id {radaId}.") : TypedResults.Json(list, PagesJson.Compact.DeputyVoteList);
    }

    private static async Task<IResult> GetSpeechAsync(PagesStore store, string speechId, CancellationToken cancellationToken) =>
        await store.GetSpeechAsync(Uri.UnescapeDataString(speechId), cancellationToken) is { } speech
            ? TypedResults.Json(speech, PagesJson.Compact.SpeechText)
            : NotFound($"No speech {speechId}.");

    private static async Task<JsonHttpResult<SiteMeta>> GetMetaAsync(PagesStore store, CancellationToken cancellationToken) =>
        TypedResults.Json(await store.GetMetaAsync(cancellationToken), PagesJson.Compact.SiteMeta);

    /// <summary>A stored page, as it is. Pages change only when rebuilt, so the build time is the ETag.</summary>
    private static IResult Stored(HttpContext http, StoredPage page)
    {
        var etag = $"\"{page.BuiltAt.UtcTicks:x}\"";
        http.Response.Headers.ETag = etag;
        http.Response.Headers.CacheControl = "public, max-age=60";
        return http.Request.Headers.IfNoneMatch.Contains(etag)
            ? TypedResults.StatusCode(StatusCodes.Status304NotModified)
            : TypedResults.Text(page.Json, "application/json; charset=utf-8");
    }

    private static ProblemHttpResult NotFound(string detail) => TypedResults.Problem(detail, statusCode: StatusCodes.Status404NotFound);
}
