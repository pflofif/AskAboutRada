using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Rada.Core.Pages;

namespace Rada.Api.Tests;

[Trait("Category", "Integration")]
public sealed class ApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private readonly HttpClient _client = api.Factory.CreateClient();

    [Theory]
    [InlineData("5599")]
    [InlineData("5599-1")]
    [InlineData("5599-п3")]
    [InlineData("5599/П")]
    public async Task Any_number_of_the_family_gets_its_stored_page(string number)
    {
        using var response = await _client.GetAsync($"/api/bills/{number}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var page = JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(), PagesJson.Compact.BillPage)!;
        Assert.Equal("5599", page.Family.Key);
        Assert.Contains(page.Stages, s => s.Stage == "R1" && s.Votes.Any(v => v is { VoteEventId: 14273, For: 275 }));
    }

    [Fact]
    public async Task Unchanged_page_answers_not_modified()
    {
        using var first = await _client.GetAsync("/api/bills/5599");
        var etag = first.Headers.ETag;
        Assert.NotNull(etag);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/bills/5599");
        request.Headers.IfNoneMatch.Add(etag);
        using var second = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Theory]
    [InlineData("/api/bills/99999")]
    [InlineData("/api/bills/про")]
    [InlineData("/api/deputies/99999")]
    [InlineData("/api/deputies/99999/votes")]
    [InlineData("/api/speeches/nothing")]
    public async Task Missing_things_are_not_found_with_a_problem_description(string path)
    {
        using var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("5599")]
    [InlineData("олігархів")]
    [InlineData("олігархи")]
    public async Task Search_finds_bills_by_number_and_by_title_words(string query)
    {
        var hits = await GetAsync($"/api/bills?query={Uri.EscapeDataString(query)}", PagesJson.Compact.IReadOnlyListBillSearchHit);

        Assert.Equal("5599", hits[0].FamilyKey);
    }

    [Fact]
    public async Task Empty_search_lists_the_latest_debated_families()
    {
        var hits = await GetAsync("/api/bills?limit=5000", PagesJson.Compact.IReadOnlyListBillSearchHit);

        Assert.Equal(33, hits.Count);
        Assert.Equal(hits.Select(h => h.LastDate).OrderDescending(), hits.Select(h => h.LastDate));
    }

    [Fact]
    public async Task Deputy_who_changed_surname_is_found_by_either_id_and_either_name()
    {
        var page = await GetAsync("/api/deputies/134", PagesJson.Compact.DeputyPage);
        var hits = await GetAsync($"/api/deputies?query={Uri.EscapeDataString("Рябуха")}", PagesJson.Compact.IReadOnlyListDeputySearchHit);

        Assert.Equal((450, "Скрипка Тетяна Василівна"), (page.RadaId, page.FullName));
        Assert.Equal(450, hits[0].RadaId);
        Assert.Equal("Слуга народу", hits[0].FactionShortName);
    }

    [Fact]
    public async Task Deputy_votes_are_listed_newest_first_and_compared_with_the_faction()
    {
        var key = await GetAsync("/api/deputies/238/votes?votes=key", PagesJson.Compact.DeputyVoteList);
        var deviations = await GetAsync("/api/deputies/238/votes?deviations=true", PagesJson.Compact.DeputyVoteList);
        var paged = await GetAsync("/api/deputies/238/votes?size=1&page=2", PagesJson.Compact.DeputyVoteList);

        Assert.Equal(2, key.Total);
        Assert.All(key.Items, v => Assert.Equal("with", v.Verdict));
        Assert.Equal([15540, 14273], key.Items.Select(v => v.VoteEventId));
        Assert.True(key.Items[0].HasPage);
        Assert.Equal(0, deviations.Total);
        Assert.Equal((4, 1), (paged.Total, paged.Items.Count));
    }

    [Fact]
    public async Task Deviations_list_only_the_votes_against_the_faction_majority()
    {
        var all = await GetAsync("/api/deputies/362/votes", PagesJson.Compact.DeputyVoteList);
        var deviations = await GetAsync("/api/deputies/362/votes?deviations=true", PagesJson.Compact.DeputyVoteList);

        Assert.Equal(4, all.Total);
        var deviation = Assert.Single(deviations.Items);
        Assert.Equal((1, "against"), (deviations.Total, deviation.Verdict));
        Assert.Contains(all.Items, v => v.VoteEventId == deviation.VoteEventId && v.Verdict == "against");
    }

    [Fact]
    public async Task Unknown_vote_filter_is_a_bad_request()
    {
        using var response = await _client.GetAsync("/api/deputies/238/votes?votes=some");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Speech_comes_in_full_paragraph_by_paragraph()
    {
        var bill = await GetAsync("/api/bills/5599", PagesJson.Compact.BillPage);
        var report = bill.Stages.SelectMany(s => s.Speeches).First(s => s.Speaker.PersonId == "ДенисЛеонтійовичМалюська.1981");

        var speech = await GetAsync($"/api/speeches/{Uri.EscapeDataString(report.SpeechId)}", PagesJson.Compact.SpeechText);

        Assert.Equal(report.SegmentIds, speech.Paragraphs.Select(p => p.SegmentId));
        Assert.StartsWith(report.Excerpt.TrimEnd('…'), speech.Paragraphs[0].Text, StringComparison.Ordinal);
        Assert.Equal(("report", "5599", null), (speech.SpeechType, speech.FamilyKey, speech.Speaker.FactionCode));
        Assert.Contains(speech.Sittings, s => s.SourceUrl == "https://www.rada.gov.ua/meeting/stenogr/show/7770.html");
    }

    [Fact]
    public async Task Speech_comes_with_the_analysis_its_bill_page_shows()
    {
        var bill = await GetAsync("/api/bills/5599", PagesJson.Compact.BillPage);
        var analysed = bill.Stages.SelectMany(s => s.Speeches).First(s => s.Analysis is { Arguments.Count: > 0 });

        var speech = await GetAsync($"/api/speeches/{Uri.EscapeDataString(analysed.SpeechId)}", PagesJson.Compact.SpeechText);

        var analysis = speech.Analysis!;
        Assert.Equal((Sources.SpeechLlm, "ollama:echo", analysed.Analysis!.Stance!.Label), (analysis.Source, analysis.Model, analysis.Stance!.Label));
        var argument = analysis.Arguments[0];
        Assert.Equal(argument.Quote, speech.Paragraphs.Single(p => p.SegmentId == argument.SegmentId).Text[argument.CharStart..argument.CharEnd]);
    }

    [Fact]
    public async Task Analysed_families_come_with_the_counts_their_pages_show()
    {
        var bill = await GetAsync("/api/bills/5599", PagesJson.Compact.BillPage);
        var hit = (await GetAsync("/api/bills?query=5599", PagesJson.Compact.IReadOnlyListBillSearchHit))[0];

        var analysed = await GetAsync("/api/analysed-bills", PagesJson.Compact.IReadOnlyListAnalysedBill);

        // The fixtures analyse 5599 only.
        var family = Assert.Single(analysed);
        Assert.Equal((hit.FamilyKey, hit.Title, hit.LastDate, hit.Debates, hit.Speeches), (family.FamilyKey, family.Title, family.LastDate, family.Debates, family.Speeches));
        Assert.Equal(bill.Stages.Sum(s => s.Votes.Count), family.Votes);
        Assert.Equal(bill.Stages.SelectMany(s => s.Speeches).Count(s => s.Analysis is { Status: "ok" }), family.AnalysedSpeeches);
        Assert.InRange(family.AnalysedSpeeches, 1, family.Speeches);
    }

    [Fact]
    public async Task Meta_tells_what_the_pages_were_built_from()
    {
        var meta = await GetAsync("/api/meta", PagesJson.Compact.SiteMeta);

        Assert.Equal((33, 465), (meta.BillPages, meta.DeputyPages));
        Assert.Equal("fixtures-rada", meta.Snapshots["rada"]);
        Assert.Equal((new DateOnly(2021, 7, 1), new DateOnly(2021, 9, 23)), (meta.TranscriptsFrom, meta.TranscriptsTo));
        Assert.NotNull(meta.PipelineVersion);
    }

    private async Task<T> GetAsync<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        using var response = await _client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        Assert.Equal(new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" }.MediaType, response.Content.Headers.ContentType?.MediaType);
        return JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(), type)!;
    }
}
