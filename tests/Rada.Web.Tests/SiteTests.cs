using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Rada.Core.Pages;

namespace Rada.Web.Tests;

[Trait("Category", "Integration")]
public sealed class SiteTests(SiteFixture site) : IClassFixture<SiteFixture>
{
    private readonly HttpClient _web = site.Web.CreateClient();

    [Fact]
    public async Task Home_lists_the_latest_debated_bills_and_the_coverage()
    {
        var html = await PageAsync("/");

        Assert.Contains("Нещодавно розглядали", html, StringComparison.Ordinal);
        Assert.Contains("href=\"bills/5599\"", html, StringComparison.Ordinal);
        Assert.Contains("01.07.2021", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bill_page_shows_debates_votes_by_faction_and_speakers()
    {
        var html = await PageAsync("/bills/5599");

        Assert.Contains("Перше читання", html, StringComparison.Ordinal);
        Assert.Contains("за основу: 275 / 39", html, StringComparison.Ordinal);
        Assert.Contains("Опозиційна платформа-за життя", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Платформа за життя та мир", html, StringComparison.Ordinal);
        Assert.Contains("Завітневич Олександр Михайлович", html, StringComparison.Ordinal);
        Assert.Contains("не депутат на дату виступу", html, StringComparison.Ordinal);
        Assert.Contains("href=\"speeches/", html, StringComparison.Ordinal);
        Assert.Contains("https://www.rada.gov.ua/meeting/stenogr/show/7770.html", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/bills/5599-1", "5599-1")]
    [InlineData("/bills/5599/%D0%9F", "5599/П")]
    public async Task Member_number_shows_the_family_page_with_a_note(string path, string number)
    {
        var html = await PageAsync(path);

        Assert.Contains($"№ {number} (", html, StringComparison.Ordinal);
        Assert.Contains("входить до сім'ї законопроєкту № 5599", html.Replace("&#x27;", "'", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/bills/99999", "Сторінки законопроєкту №\u00A099999 немає")]
    [InlineData("/deputies/99999", "Депутата з ID 99999 немає")]
    [InlineData("/speeches/nothing", "Такого виступу немає")]
    [InlineData("/bills/5599/debates/2021-07-01/1", "Такого обговорення немає")]
    [InlineData("/no/such/page", "Сторінки не знайдено")]
    public async Task Missing_things_answer_not_found_with_a_message_inside_the_site(string path, string message)
    {
        using var response = await _web.GetAsync(path);

        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(WebUtility.HtmlDecode(html).Contains(message, StringComparison.Ordinal), html);
        Assert.Contains("role=\"search\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_leads_to_the_showcase_of_analysed_bills_before_the_latest_ones()
    {
        var html = await PageAsync("/");

        var showcase = html.IndexOf("Добірка обговорень", StringComparison.Ordinal);
        var latest = html.IndexOf("Нещодавно розглядали", StringComparison.Ordinal);
        Assert.InRange(showcase, 0, latest);
        Assert.Matches(
            @"href=""bills/5599"">№ 5599</a>[^<]*<span class=""note""><span class=""nowrap"">востаннє \d\d\.\d\d\.\d{4}</span> · "
            + @"<span class=""nowrap"">\d+ виступ\w*</span> · <span class=""nowrap"">\d+ голосуван\w*</span></span>",
            html[showcase..latest]);
        Assert.DoesNotContain("модель прочитала", html, StringComparison.Ordinal);
        Assert.DoesNotContain("мовна модель", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Showcase_says_how_many_speeches_the_model_read_only_when_its_conclusions_are_shown()
    {
        using var api = site.Api.CreateClient();
        var analysed = JsonSerializer.Deserialize(await api.GetStringAsync("/api/analysed-bills"), PagesJson.Compact.IReadOnlyListAnalysedBill)!;
        using var shown = site.Web.WithWebHostBuilder(host => host.UseSetting("Site:ShowModelConclusions", "true"));
        using var client = shown.CreateClient();

        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative));

        Assert.Matches($@" · <span class=""nowrap"">модель прочитала {analysed[0].AnalysedSpeeches} пром\w+</span></span>", html);
        Assert.Contains("Це висновок моделі, його якість ще не виміряно.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_says_which_bills_have_votes_only()
    {
        var html = await PageAsync("/");

        Assert.Contains("«мобілізація»", html, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<!\d)0 виступів", html);
    }

    [Fact]
    public async Task Bill_timeline_keeps_member_numbers_whole_and_labels_counts_for_phones()
    {
        var html = await PageAsync("/bills/5599");

        Assert.Contains("<span class=\"nowrap\">№ 5599-1</span>", html, StringComparison.Ordinal);
        Assert.Contains("data-label=\"Виступів\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Words_do_not_run_into_links_or_choices()
    {
        using var api = site.Api.CreateClient();
        var bill = JsonSerializer.Deserialize(await api.GetStringAsync("/api/bills/5599"), PagesJson.Compact.BillPage)!;
        var speaker = bill.Stages.SelectMany(s => s.Speeches).First(s => s.OwnVotes.Count > 0 && s.Speaker.DeputyPage is not null).Speaker.DeputyPage;

        foreach (var path in new[] { "/", "/bills/5599", $"/deputies/{speaker}", "/deputies/238/votes?votes=key&deviations=false" })
        {
            var html = await PageAsync(path);

            Assert.DoesNotMatch(@"</a>\p{L}", html);
            Assert.DoesNotMatch(@"\p{L}<span class=""choice", html);
        }
    }

    [Fact]
    public async Task Debate_has_a_page_of_its_own()
    {
        var html = await PageAsync("/bills/5599/debates/2021-07-01/20210701183");

        Assert.Contains("обговорення 1 з", html, StringComparison.Ordinal);
        Assert.Contains("Голосування: 4", html, StringComparison.Ordinal);
        Assert.Contains("Виступи: 8", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deputy_page_by_the_older_id_shows_the_current_name_and_factions()
    {
        var html = await PageAsync("/deputies/134");

        Assert.Contains("Скрипка Тетяна Василівна", html, StringComparison.Ordinal);
        Assert.Contains("Раніше: Рябуха Тетяна Василівна", html, StringComparison.Ordinal);
        Assert.Contains("Слуга народу", html, StringComparison.Ordinal);
        Assert.Contains("Не так, як більшість фракції", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deputy_votes_page_filters_the_votes_that_decide_a_bill()
    {
        var html = await PageAsync("/deputies/238/votes?votes=key&deviations=false");

        Assert.Contains("2 голосування", html, StringComparison.Ordinal);
        Assert.Contains("як більшість фракції", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Speech_page_shows_the_paragraphs_as_said()
    {
        using var api = site.Api.CreateClient();
        var bill = JsonSerializer.Deserialize(await api.GetStringAsync("/api/bills/5599"), PagesJson.Compact.BillPage)!;
        var speech = bill.Stages.SelectMany(s => s.Speeches).First(s => s.Speaker.PersonId == "ОлександрМихайловичЗавітневич.1973");
        var text = JsonSerializer.Deserialize(await api.GetStringAsync($"/api/speeches/{Uri.EscapeDataString(speech.SpeechId)}"), PagesJson.Compact.SpeechText)!;

        var html = await PageAsync($"/speeches/{Uri.EscapeDataString(speech.SpeechId)}");

        Assert.Contains($"id=\"{text.Paragraphs[0].SegmentId}\"", html, StringComparison.Ordinal);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(text.Paragraphs[0].Text[..40]), html, StringComparison.Ordinal);
        Assert.Contains("Слуга народу", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Conclusions_of_the_model_stay_hidden_unless_the_site_is_asked_to_show_them()
    {
        var speech = await AnalysedSpeechAsync();

        var bill = await PageAsync("/bills/5599");
        var page = await PageAsync($"/speeches/{Uri.EscapeDataString(speech.SpeechId)}");

        Assert.DoesNotContain("висновок моделі", bill, StringComparison.Ordinal);
        Assert.DoesNotContain("висновок моделі", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<mark>", page, StringComparison.Ordinal);
        Assert.Contains("Лише факти з даних, без висновків моделей.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shown_conclusions_of_the_model_are_labelled_and_quote_the_transcript()
    {
        var speech = await AnalysedSpeechAsync();
        var argument = speech.Analysis!.Arguments[0];
        using var shown = site.Web.WithWebHostBuilder(host => host.UseSetting("Site:ShowModelConclusions", "true"));
        using var client = shown.CreateClient();

        var bill = await client.GetStringAsync(new Uri("/bills/5599", UriKind.Relative));
        var page = await client.GetStringAsync(new Uri($"/speeches/{Uri.EscapeDataString(speech.SpeechId)}", UriKind.Relative));

        Assert.Contains("висновок моделі", bill, StringComparison.Ordinal);
        Assert.Contains("echo · промпт 2.0.0 · якість ще не виміряно", bill, StringComparison.Ordinal);
        Assert.Contains("<span class=\"label pro\">за</span>", bill, StringComparison.Ordinal);
        Assert.Contains("1/1", bill, StringComparison.Ordinal);
        Assert.Contains($"<mark>{System.Net.WebUtility.HtmlEncode(argument.Quote)}</mark>", page, StringComparison.Ordinal);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(speech.Analysis.Stance!.Rationale), page, StringComparison.Ordinal);
        Assert.Contains("висновки мовної моделі позначено окремо", page, StringComparison.Ordinal);
        Assert.DoesNotContain("без висновків моделей", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_finds_a_deputy_by_an_earlier_name()
    {
        var html = await PageAsync($"/?q={Uri.EscapeDataString("Рябуха")}");

        Assert.Contains("href=\"deputies/450\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task About_page_credits_the_sources()
    {
        var html = await PageAsync("/about");

        Assert.Contains("CC BY 4.0", html, StringComparison.Ordinal);
        Assert.Contains("data.rada.gov.ua", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stylesheet_reaches_a_browser_when_the_site_runs_from_its_build_output()
    {
        // Production from bin/ (not published) is how the site runs for benchmarks; browsers ask for gzip.
        using var production = site.Web.WithWebHostBuilder(host => host.UseEnvironment("Production"));
        using var client = production.CreateClient();
        var home = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        var href = Regex.Match(home, "<link rel=\"stylesheet\" href=\"([^\"]+)\"").Groups[1].Value;
        using var request = new HttpRequestMessage(HttpMethod.Get, "/" + href);
        request.Headers.AcceptEncoding.ParseAdd("gzip, deflate, br, zstd");

        using var response = await client.SendAsync(request);
        await using var body = await response.Content.ReadAsStreamAsync();
        await using var decoded = response.Content.Headers.ContentEncoding.Contains("gzip") ? new GZipStream(body, CompressionMode.Decompress)
            : response.Content.Headers.ContentEncoding.Contains("br") ? new BrotliStream(body, CompressionMode.Decompress) : body;
        using var reader = new StreamReader(decoded);
        var css = await reader.ReadToEndAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("--ink:", css, StringComparison.Ordinal);
    }

    /// <summary>A speech of 5599 with a verified quote, as the API gives it in full.</summary>
    private async Task<SpeechText> AnalysedSpeechAsync()
    {
        using var api = site.Api.CreateClient();
        var bill = JsonSerializer.Deserialize(await api.GetStringAsync(new Uri("/api/bills/5599", UriKind.Relative)), PagesJson.Compact.BillPage)!;
        var speech = bill.Stages.SelectMany(s => s.Speeches).First(s => s.Analysis is { Arguments.Count: > 0 });
        return JsonSerializer.Deserialize(await api.GetStringAsync(new Uri($"/api/speeches/{Uri.EscapeDataString(speech.SpeechId)}", UriKind.Relative)), PagesJson.Compact.SpeechText)!;
    }

    private async Task<string> PageAsync(string path)
    {
        using var response = await _web.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode}\n{html}");
        return html;
    }
}
