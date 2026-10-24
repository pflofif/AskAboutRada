// Measures how fast every page opens: each bill family, each debate page of the large families,
// each deputy, a deputy's votes, a sample of speeches and a few searches, through the site and the
// API. Requests go one at a time; the time is to the last byte of the response.
//
//   dotnet run tools/bench-pages.cs -- --api http://localhost:5280 --web http://localhost:5290 --out docs/reports/web-performance.md
//
// Run the API and the site in Release against the full database first (README §12).

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

var options = Options.Parse(args);
using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None }) { Timeout = TimeSpan.FromMinutes(2) };
var started = DateTimeOffset.UtcNow;

// First requests after start pay for JIT compilation and connection pools; they are reported apart.
var startup = new List<Sample>
{
    await Measure.GetAsync(http, "startup", options.Web, "/"),
    await Measure.GetAsync(http, "startup", options.Api, "/api/meta"),
};

using var metaJson = JsonDocument.Parse(await http.GetStringAsync(new Uri(options.Api, "/api/meta")));
var meta = metaJson.RootElement;
using var billsJson = JsonDocument.Parse(await http.GetStringAsync(new Uri(options.Api, "/api/bills?limit=5000")));
var families = billsJson.RootElement.EnumerateArray()
    .Select(b => (Key: b.GetProperty("family_key").GetString()!, Speeches: b.GetProperty("speeches").GetInt32()))
    .ToList();
using var deputiesJson = JsonDocument.Parse(await http.GetStringAsync(new Uri(options.Api, "/api/deputies?limit=5000")));
var deputies = deputiesJson.RootElement.EnumerateArray().Select(d => d.GetProperty("rada_id").GetInt32()).ToList();

var samples = new List<Sample>();
var speechIds = new List<string>();
var debatePaths = new List<string>();
foreach (var (key, speeches) in families)
{
    var group = speeches > 0 ? "bill_with_speeches" : "bill_votes_only";
    var api = await Measure.GetAsync(http, "api_" + group, options.Api, "/api/bills/" + Uri.EscapeDataString(key), keepBody: true);
    samples.Add(api with { Body = null });
    samples.Add(await Measure.GetAsync(http, "web_" + group, options.Web, "/bills/" + Uri.EscapeDataString(key)));

    // Speech ids for a sample, and the debate pages of the families too large for one page.
    using var page = JsonDocument.Parse(api.Body!);
    var stages = page.RootElement.GetProperty("stages").EnumerateArray().ToList();
    speechIds.AddRange(stages.SelectMany(s => s.GetProperty("speeches").EnumerateArray()).Select(s => s.GetProperty("speech_id").GetString()!));
    var votes = stages.Sum(s => s.GetProperty("votes").GetArrayLength());
    if (votes > options.InlineLimit || speeches > options.InlineLimit)
    {
        debatePaths.AddRange(stages.Select(s =>
            $"/bills/{Uri.EscapeDataString(key)}/debates/{s.GetProperty("date").GetString()}/{s.GetProperty("question_id").GetInt64()}"));
    }
}

foreach (var path in debatePaths)
{
    samples.Add(await Measure.GetAsync(http, "web_debate", options.Web, path));
}

foreach (var id in deputies)
{
    samples.Add(await Measure.GetAsync(http, "api_deputy", options.Api, $"/api/deputies/{id}"));
    samples.Add(await Measure.GetAsync(http, "web_deputy", options.Web, $"/deputies/{id}"));
    samples.Add(await Measure.GetAsync(http, "api_deputy_votes", options.Api, $"/api/deputies/{id}/votes"));
    samples.Add(await Measure.GetAsync(http, "web_deputy_votes", options.Web, $"/deputies/{id}/votes"));
}

var random = new Random(20261024);
foreach (var id in speechIds.OrderBy(_ => random.Next()).Take(options.Speeches))
{
    samples.Add(await Measure.GetAsync(http, "web_speech", options.Web, "/speeches/" + Uri.EscapeDataString(id)));
}

foreach (var query in new[] { "5599", "2178-10", "олігарх", "мобілізац", "бюджет", "Бойко", "Скрипка" })
{
    samples.Add(await Measure.GetAsync(http, "web_search", options.Web, "/?q=" + Uri.EscapeDataString(query)));
}

// The same bill pages again: the database and the site now have them warm.
foreach (var (key, speeches) in families.Where(f => f.Speeches > 0))
{
    samples.Add(await Measure.GetAsync(http, "web_bill_with_speeches_again", options.Web, "/bills/" + Uri.EscapeDataString(key)));
}

var report = Report.Write(options, meta, startup, samples, started, DateTimeOffset.UtcNow);
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.Out))!);
await File.WriteAllTextAsync(options.Out, report.ReplaceLineEndings("\n"));
Console.WriteLine(report);
return samples.Any(s => s.Status != 200) ? 1 : 0;

internal sealed record Options(Uri Api, Uri Web, string Out, int Speeches, int InlineLimit)
{
    public static Options Parse(string[] args)
    {
        string Value(string name, string fallback) =>
            args.SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? fallback;

        return new Options(
            new Uri(Value("--api", "http://localhost:5280")),
            new Uri(Value("--web", "http://localhost:5290")),
            Value("--out", Path.Combine("docs", "reports", "web-performance.md")),
            int.Parse(Value("--speeches", "500"), CultureInfo.InvariantCulture),
            // Rada.Web Bill.razor InlineLimit: larger families show each debate on its own page.
            int.Parse(Value("--inline-limit", "150"), CultureInfo.InvariantCulture));
    }
}

internal sealed record Sample(string Group, string Path, int Status, long Bytes, double Milliseconds, byte[]? Body = null);

internal static class Measure
{
    public static async Task<Sample> GetAsync(HttpClient http, string group, Uri root, string path, bool keepBody = false)
    {
        var watch = Stopwatch.StartNew();
        using var response = await http.GetAsync(new Uri(root, path), HttpCompletionOption.ResponseHeadersRead);
        var body = await response.Content.ReadAsByteArrayAsync();
        watch.Stop();
        return new Sample(group, path, (int)response.StatusCode, body.Length, watch.Elapsed.TotalMilliseconds, keepBody ? body : null);
    }
}

internal static class Report
{
    private const double Target = 300;

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    private static readonly (string Group, string Label)[] Groups =
    [
        ("web_bill_with_speeches", "Сторінка законопроєкту з виступами (сайт)"),
        ("api_bill_with_speeches", "Сторінка законопроєкту з виступами (API)"),
        ("web_bill_with_speeches_again", "Те саме повторно (сайт)"),
        ("web_bill_votes_only", "Сторінка законопроєкту лише з голосуваннями (сайт)"),
        ("web_debate", "Окреме обговорення великої сім'ї (сайт)"),
        ("web_deputy", "Сторінка депутата (сайт)"),
        ("api_deputy", "Сторінка депутата (API)"),
        ("web_deputy_votes", "Голосування депутата, перша сторінка (сайт)"),
        ("api_deputy_votes", "Голосування депутата, перша сторінка (API)"),
        ("web_speech", "Повний текст виступу (сайт, вибірка)"),
        ("web_search", "Пошук (сайт)"),
    ];

    public static string Write(Options options, JsonElement meta, IReadOnlyList<Sample> startup, IReadOnlyList<Sample> samples, DateTimeOffset started, DateTimeOffset finished)
    {
        var md = new StringBuilder();
        md.AppendLine("# Швидкість сторінок").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"> Згенеровано `tools/bench-pages.cs` {finished:yyyy-MM-dd HH:mm} UTC за {(finished - started).TotalMinutes:0.0} хв. Конвеєр {meta.GetProperty("pipeline_version").GetString()}.");
        md.AppendLine(CultureInfo.InvariantCulture, $"> Машина: {Environment.ProcessorCount} логічних ядер, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, .NET {Environment.Version}.");
        md.AppendLine("> API і сайт у Release, щойно запущені, на тій самій машині, що й PostgreSQL; кеш бази теплий (її не перезапускали). Запити по одному; час — до останнього байта відповіді.").AppendLine();

        md.AppendLine(CultureInfo.InvariantCulture, $"**Ціль M2:** кожна сторінка законопроєкту, що обговорювався в залі, відкривається швидше за {Target:0} мс.");
        var target = samples.Where(s => s.Group == "web_bill_with_speeches").ToList();
        var slow = target.Count(s => s.Milliseconds >= Target);
        var worst = target.MaxBy(s => s.Milliseconds);
        md.AppendLine(CultureInfo.InvariantCulture,
            $"Сторінок: {target.Count}, з них відповіли не 200: {target.Count(s => s.Status != 200)}; повільніших за ціль: **{slow}**; найповільніша — `{worst?.Path}`, {Ms(worst?.Milliseconds ?? 0)}.").AppendLine();

        md.AppendLine("## Усі сторінки").AppendLine();
        md.AppendLine("| Що | Запитів | Не 200 | p50 | p95 | p99 | max | ≥ 300 мс | Найбільша відповідь |");
        md.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var (group, label) in Groups)
        {
            var rows = samples.Where(s => s.Group == group).ToList();
            if (rows.Count == 0)
            {
                continue;
            }

            var ms = rows.Select(s => s.Milliseconds).Order().ToList();
            md.AppendLine(CultureInfo.InvariantCulture,
                $"| {label} | {rows.Count} | {rows.Count(s => s.Status != 200)} | {Ms(Percentile(ms, 0.5))} | {Ms(Percentile(ms, 0.95))} | {Ms(Percentile(ms, 0.99))} | {Ms(ms[^1])} | {rows.Count(s => s.Milliseconds >= Target)} | {Size(rows.Max(s => s.Bytes))} |");
        }

        md.AppendLine().AppendLine("## Найповільніші сторінки сайту").AppendLine();
        md.AppendLine("| Сторінка | Час | Розмір | Статус |").AppendLine("|---|---|---|---|");
        foreach (var s in samples.Where(s => s.Group.StartsWith("web_", StringComparison.Ordinal)).OrderByDescending(s => s.Milliseconds).Take(10))
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"| `{Uri.UnescapeDataString(s.Path)}` | {Ms(s.Milliseconds)} | {Size(s.Bytes)} | {s.Status} |");
        }

        md.AppendLine().AppendLine("## Перші запити після старту").AppendLine();
        md.AppendLine("Перший запит до щойно запущеного процесу платить за JIT-компіляцію і пули з'єднань; до цілі він не входить.").AppendLine();
        md.AppendLine("| Запит | Час |").AppendLine("|---|---|");
        foreach (var s in startup)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"| `{s.Path}` | {Ms(s.Milliseconds)} |");
        }

        var errors = samples.Where(s => s.Status != 200).ToList();
        md.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"Відповідей не 200: {errors.Count}.");
        foreach (var s in errors.Take(10))
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"- `{s.Path}`: {s.Status}");
        }

        md.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"Сторінки законопроєктів з понад {options.InlineLimit} голосуваннями чи виступами показують кожне обговорення окремою сторінкою.");
        return md.ToString();
    }

    private static double Percentile(List<double> sorted, double p) => sorted[(int)Math.Min(sorted.Count - 1, Math.Ceiling(p * sorted.Count) - 1)];

    private static string Ms(double ms) => ms.ToString("0", Uk) + " мс";

    private static string Size(long bytes) => bytes >= 1_000_000 ? (bytes / 1e6).ToString("0.0", Uk) + " МБ" : (bytes / 1e3).ToString("0", Uk) + " КБ";
}
