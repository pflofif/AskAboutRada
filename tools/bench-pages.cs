// Measures how fast every page opens: each bill family, each debate page of the large families,
// each deputy, a deputy's votes, a sample of speeches and a few searches, through the site and the
// API. Requests go one at a time; the time is to the last byte of the response.
//
//   dotnet run tools/bench-pages.cs -- --api http://localhost:5280 --web http://localhost:5290 --out docs/en/reports/web-performance.md
//
// Writes the report in English to --out, which must be in an en folder, and in Ukrainian under the same name in the
// sibling uk folder (docs/uk/reports/web-performance.md).
//
// Run the API and the site in Release against the full database first (docs/en/running.md).

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

var options = Options.Parse(args);
// The report is bilingual (AGENTS.md, "Languages"): <out> in English and the same path under the sibling uk folder in
// Ukrainian, from the same samples (docs/en/reports/web-performance.md → docs/uk/reports/web-performance.md).
var outPath = Path.GetFullPath(options.Out);
List<string> belowEn = [Path.GetFileName(outPath)];
var enFolder = Path.GetDirectoryName(outPath);
while (!string.IsNullOrEmpty(enFolder) && Path.GetFileName(enFolder) != "en")
{
    belowEn.Insert(0, Path.GetFileName(enFolder));
    enFolder = Path.GetDirectoryName(enFolder);
}

if (string.IsNullOrEmpty(enFolder))
{
    Console.Error.WriteLine($"--out must be under an 'en' folder: {options.Out}");
    return 2;
}

var outUk = Path.Combine([Path.GetDirectoryName(enFolder)!, "uk", .. belowEn]);
var switchUp = string.Concat(Enumerable.Repeat("../", belowEn.Count));
var samePath = string.Join('/', belowEn);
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

var finished = DateTimeOffset.UtcNow;
var english = $"**English** · [Українська]({switchUp}uk/{samePath})\n\n" + Report.Write(options, meta, startup, samples, started, finished, ukrainian: false);
var ukrainian = $"[English]({switchUp}en/{samePath}) · **Українська**\n\n" + Report.Write(options, meta, startup, samples, started, finished, ukrainian: true);
Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
Directory.CreateDirectory(Path.GetDirectoryName(outUk)!);
await File.WriteAllTextAsync(options.Out, english.ReplaceLineEndings("\n"));
await File.WriteAllTextAsync(outUk, ukrainian.ReplaceLineEndings("\n"));
Console.WriteLine(english);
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
            Value("--out", Path.Combine("docs", "en", "reports", "web-performance.md")),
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

    private static readonly (string Group, string English, string Ukrainian)[] Groups =
    [
        ("web_bill_with_speeches", "Bill page with speeches (site)", "Сторінка законопроєкту з виступами (сайт)"),
        ("api_bill_with_speeches", "Bill page with speeches (API)", "Сторінка законопроєкту з виступами (API)"),
        ("web_bill_with_speeches_again", "The same again (site)", "Те саме повторно (сайт)"),
        ("web_bill_votes_only", "Bill page with votes only (site)", "Сторінка законопроєкту лише з голосуваннями (сайт)"),
        ("web_debate", "A debate of a large family on its own page (site)", "Окреме обговорення великої сім'ї (сайт)"),
        ("web_deputy", "Deputy page (site)", "Сторінка депутата (сайт)"),
        ("api_deputy", "Deputy page (API)", "Сторінка депутата (API)"),
        ("web_deputy_votes", "A deputy's votes, first page (site)", "Голосування депутата, перша сторінка (сайт)"),
        ("api_deputy_votes", "A deputy's votes, first page (API)", "Голосування депутата, перша сторінка (API)"),
        ("web_speech", "Full text of a speech (site, sample)", "Повний текст виступу (сайт, вибірка)"),
        ("web_search", "Search (site)", "Пошук (сайт)"),
    ];

    public static string Write(Options options, JsonElement meta, IReadOnlyList<Sample> startup, IReadOnlyList<Sample> samples, DateTimeOffset started, DateTimeOffset finished, bool ukrainian)
    {
        string T(string english, string ukr) => ukrainian ? ukr : english;
        var culture = ukrainian ? Uk : CultureInfo.InvariantCulture;
        string Ms(double ms) => ms.ToString("0", culture) + T(" ms", " мс");
        string Size(long bytes) => bytes >= 1_000_000 ? (bytes / 1e6).ToString("0.0", culture) + T(" MB", " МБ") : (bytes / 1e3).ToString("0", culture) + T(" kB", " КБ");

        var md = new StringBuilder();
        var minutes = (finished - started).TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture);
        var pipeline = meta.GetProperty("pipeline_version").GetString();
        md.AppendLine(T("# Page speed", "# Швидкість сторінок")).AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"{T("> Generated by", "> Згенеровано")} `tools/bench-pages.cs` {finished:yyyy-MM-dd HH:mm} UTC {T($"in {minutes} min. Pipeline", $"за {minutes} хв. Конвеєр")} {pipeline}.");
        md.AppendLine(CultureInfo.InvariantCulture, $"{T("> Machine:", "> Машина:")} {Environment.ProcessorCount} {T("logical cores", "логічних ядер")}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, .NET {Environment.Version}.");
        md.AppendLine(T("> The API and the site in Release, just started, on the same machine as PostgreSQL; the database cache is warm (it was not restarted). One request at a time; the time is to the last byte of the response.",
                        "> API і сайт у Release, щойно запущені, на тій самій машині, що й PostgreSQL; кеш бази теплий (її не перезапускали). Запити по одному; час — до останнього байта відповіді.")).AppendLine();

        md.AppendLine(CultureInfo.InvariantCulture, $"{T("**M2 target:** every page of a bill debated in the chamber opens in under", "**Ціль M2:** кожна сторінка законопроєкту, що обговорювався в залі, відкривається швидше за")} {Ms(Target)}.");
        var target = samples.Where(s => s.Group == "web_bill_with_speeches").ToList();
        var slow = target.Count(s => s.Milliseconds >= Target);
        var worst = target.MaxBy(s => s.Milliseconds);
        var notOk = target.Count(s => s.Status != 200);
        md.AppendLine(CultureInfo.InvariantCulture, $"{T($"Pages: {target.Count}, of them not 200: {notOk}; slower than the target: **{slow}**; the slowest is", $"Сторінок: {target.Count}, з них відповіли не 200: {notOk}; повільніших за ціль: **{slow}**; найповільніша —")} `{worst?.Path}`, {Ms(worst?.Milliseconds ?? 0)}.").AppendLine();

        md.AppendLine(T("## All pages", "## Усі сторінки")).AppendLine();
        md.AppendLine(T("| What | Requests | Not 200 | p50 | p95 | p99 | max | ≥ 300 ms | Largest response |",
                        "| Що | Запитів | Не 200 | p50 | p95 | p99 | max | ≥ 300 мс | Найбільша відповідь |"));
        md.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var (group, labelEn, labelUk) in Groups)
        {
            var rows = samples.Where(s => s.Group == group).ToList();
            if (rows.Count == 0)
            {
                continue;
            }

            var ms = rows.Select(s => s.Milliseconds).Order().ToList();
            md.AppendLine(CultureInfo.InvariantCulture,
                $"| {T(labelEn, labelUk)} | {rows.Count} | {rows.Count(s => s.Status != 200)} | {Ms(Percentile(ms, 0.5))} | {Ms(Percentile(ms, 0.95))} | {Ms(Percentile(ms, 0.99))} | {Ms(ms[^1])} | {rows.Count(s => s.Milliseconds >= Target)} | {Size(rows.Max(s => s.Bytes))} |");
        }

        md.AppendLine().AppendLine(T("## The slowest pages of the site", "## Найповільніші сторінки сайту")).AppendLine();
        md.AppendLine(T("| Page | Time | Size | Status |", "| Сторінка | Час | Розмір | Статус |")).AppendLine("|---|---|---|---|");
        foreach (var s in samples.Where(s => s.Group.StartsWith("web_", StringComparison.Ordinal)).OrderByDescending(s => s.Milliseconds).Take(10))
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"| `{Uri.UnescapeDataString(s.Path)}` | {Ms(s.Milliseconds)} | {Size(s.Bytes)} | {s.Status} |");
        }

        md.AppendLine().AppendLine(T("## First requests after start", "## Перші запити після старту")).AppendLine();
        md.AppendLine(T("The first request to a process that has just started pays for JIT compilation and connection pools; it does not count towards the target.",
                        "Перший запит до щойно запущеного процесу платить за JIT-компіляцію і пули з'єднань; до цілі він не входить.")).AppendLine();
        md.AppendLine(T("| Request | Time |", "| Запит | Час |")).AppendLine("|---|---|");
        foreach (var s in startup)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"| `{s.Path}` | {Ms(s.Milliseconds)} |");
        }

        var errors = samples.Where(s => s.Status != 200).ToList();
        md.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"{T("Responses other than 200:", "Відповідей не 200:")} {errors.Count}.");
        foreach (var s in errors.Take(10))
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"- `{s.Path}`: {s.Status}");
        }

        md.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"{T($"Bill pages with more than {options.InlineLimit} votes or speeches show each debate on its own page.", $"Сторінки законопроєктів з понад {options.InlineLimit} голосуваннями чи виступами показують кожне обговорення окремою сторінкою.")}");
        return md.ToString();
    }

    private static double Percentile(List<double> sorted, double p) => sorted[(int)Math.Min(sorted.Count - 1, Math.Ceiling(p * sorted.Count) - 1)];
}
