using System.Net;
using System.Text.Json;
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
    [InlineData("/bills/99999", "Сторінки законопроєкту № 99999 немає")]
    [InlineData("/deputies/99999", "Депутата з ID 99999 немає")]
    [InlineData("/speeches/nothing", "Такого виступу немає")]
    [InlineData("/bills/5599/debates/2021-07-01/1", "Такого обговорення немає")]
    [InlineData("/no/such/page", "Сторінки не знайдено")]
    public async Task Missing_things_answer_not_found_with_a_message(string path, string message)
    {
        using var response = await _web.GetAsync(path);

        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(html.Contains(message, StringComparison.Ordinal), html);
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

    private async Task<string> PageAsync(string path)
    {
        using var response = await _web.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode}\n{html}");
        return html;
    }
}
