#:package ModelContextProtocol.Core

// Calls the AskAboutRada MCP server the way Claude would and measures every answer: the tool list, the calls behind the
// questions of docs/en/plans/mcp.md §8.2, and the paging of the longest answers (bill 2178, the whole roll call),
// each with its time, size and estimated tokens. Fails when an answer is over the budget (24 KB) or an expected
// answer is an error.
//
//   dotnet run tools/mcp-smoke.cs -- --url http://localhost:5300/mcp
//   dotnet run tools/mcp-smoke.cs -- --url https://<app>.azurecontainerapps.io/mcp --out smoke.md
//
// The token estimate is Cyrillic characters / 2.2 + other characters / 3.2: conservative for Ukrainian text, not a
// count by any tokenizer.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

const int Budget = 24 * 1024;

var url = Arg("--url") ?? "http://localhost:5300/mcp";
var outPath = Arg("--out");
var report = new StringBuilder();
var failures = new List<string>();

var connectStarted = Stopwatch.GetTimestamp();
await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri(url),
    TransportMode = HttpTransportMode.StreamableHttp,
}));
var tools = await client.ListToolsAsync();
var connected = Stopwatch.GetElapsedTime(connectStarted);

Line($"# MCP smoke test: {url}");
Line();
Line($"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC. Server {client.ServerInfo?.Name} {client.ServerInfo?.Version}; connected and listed {tools.Count} tools in "
    + $"{connected.TotalMilliseconds:F0} ms; instructions {client.ServerInstructions?.Length ?? 0} characters.");
Line();
Line($"Tools: {string.Join(", ", tools.Select(t => t.Name))}.");
Line();
Line("| # | Call | ms | Bytes | Tokens (est.) | Result |");
Line("|---|---|---|---|---|---|");

var conclusions = tools.Any(t => t.Name == "get_model_conclusions");
var calls = new List<(string Label, string Tool, Dictionary<string, object?> Args)>
{
    ("1", "get_bill", new() { ["number"] = "5599" }),
    ("2, 7", "get_vote", new() { ["vote_event_id"] = 15540 }),
    ("3", "get_debate", new() { ["number"] = "5599", ["stage"] = "R1" }),
    ("4", "search_deputies", new() { ["query"] = "Веніславський" }),
    ("4", "search_speeches", new() { ["bill"] = "5599", ["speaker_rada_id"] = 285, ["stage"] = "R2" }),
    ("5", "search_deputies", new() { ["query"] = "Буймістер" }),
    ("5", "get_deputy_votes", new() { ["rada_id"] = 200, ["bill"] = "5599" }),
    ("6", "get_deputy", new() { ["rada_id"] = 285 }),
    ("6", "get_deputy_votes", new() { ["rada_id"] = 285, ["against_faction_majority"] = true, ["deciding_only"] = true }),
    ("9", "get_debate", new() { ["number"] = "5599", ["stage"] = "R2" }),
    ("10", "get_debate", new() { ["number"] = "5599-П" }),
    ("11", "search_speeches", new() { ["bill"] = "5599", ["query"] = "РНБО" }),
    ("12", "search_bills", new() { ["query"] = "олігарх" }),
    ("13", "search_deputies", new() { ["query"] = "Тимошенко" }),
    ("13", "get_deputy_votes", new() { ["rada_id"] = 362, ["bill"] = "5599" }),
    ("13", "search_speeches", new() { ["bill"] = "5599", ["speaker_rada_id"] = 362 }),
    ("14", "get_bill", new() { ["number"] = "15555" }),
    ("15", "get_coverage", new()),
    ("—", "search_bills", new() { ["query"] = "№ 5599" }),
    ("—", "get_bill", new() { ["number"] = "2178" }),
    ("—", "get_speech", new() { ["speech_id"] = "202109232:20210923:ФедірВолодимировичВеніславський.1969:0" }),
};
if (conclusions)
{
    calls.Add(("8", "get_model_conclusions", new() { ["bill"] = "5599", ["argument_polarity"] = "con" }));
}

var row = 0;
foreach (var (label, tool, arguments) in calls)
{
    await CallAsync(label, tool, arguments, expectError: false);
}

await CallAsync("—", "get_bill", new() { ["number"] = "5598" }, expectError: true);
await CallAsync("—", "get_debate", new() { ["number"] = "5599", ["stage"] = "R9" }, expectError: true);

// The largest debate of 2178 and the whole roll call of 15540, page by page: every row exactly once.
var bill2178 = await CallAsync("—", "get_bill", new() { ["number"] = "2178" }, expectError: false, quiet: true);
var largest = bill2178.GetProperty("debates").GetProperty("rows").EnumerateArray().MaxBy(d => d.GetProperty("votes").GetInt32() + d.GetProperty("speeches").GetInt32());
await PageAsync("get_debate", new()
{
    ["question_id"] = largest.GetProperty("question_id").GetInt64(),
    ["date"] = largest.GetProperty("date").GetString(),
}, ["speeches", "votes"]);
await PageAsync("get_vote", new() { ["vote_event_id"] = 15540, ["deputies"] = "all" }, ["roll_call"]);

Line();
Line(failures.Count == 0 ? "No failures." : "Failures:\n\n" + string.Join('\n', failures.Select(f => "- " + f)));
if (outPath is not null)
{
    await File.WriteAllTextAsync(outPath, report.ToString());
}

return failures.Count == 0 ? 0 : 1;

async Task<JsonElement> CallAsync(string label, string tool, Dictionary<string, object?> arguments, bool expectError, bool quiet = false)
{
    var started = Stopwatch.GetTimestamp();
    var result = await client.CallToolAsync(tool, arguments);
    var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));
    var bytes = Encoding.UTF8.GetByteCount(text);
    var isError = result.IsError == true;
    var call = $"{tool}({string.Join(", ", arguments.Select(a => $"{a.Key}={Show(a.Value)}"))})";
    if (bytes > Budget)
    {
        failures.Add($"{call}: {bytes} bytes, over the budget of {Budget}");
    }

    if (isError != expectError)
    {
        failures.Add($"{call}: {(isError ? "an error" : "no error")}: {Shorten(text, 300)}");
    }

    if (!isError && (result.StructuredContent is not { } structured || !JsonElement.DeepEquals(structured, JsonElement.Parse(text))))
    {
        failures.Add($"{call}: structuredContent is missing or differs from the text");
    }

    if (!quiet)
    {
        Line($"| {++row} ({label}) | `{call.Replace("|", "\\|", StringComparison.Ordinal)}` | {elapsed:F0} | {bytes:N0} | {Tokens(text):N0} | "
            + $"{(isError ? "error: " : "")}{Shorten(text, 90).Replace("|", "\\|", StringComparison.Ordinal)} |");
    }

    return JsonElement.Parse(text);
}

async Task PageAsync(string tool, Dictionary<string, object?> arguments, string[] lists)
{
    var seen = lists.ToDictionary(l => l, _ => 0);
    var totals = new Dictionary<string, int>();
    string? cursor = null;
    var pages = 0;
    do
    {
        var page = await CallAsync($"page {++pages}", tool, cursor is null ? arguments : new(arguments) { ["cursor"] = cursor }, expectError: false);
        foreach (var list in lists)
        {
            var block = page.GetProperty(list);
            seen[list] += block.GetProperty("rows").GetArrayLength();
            if (block.TryGetProperty("total", out var total))
            {
                totals[list] = total.GetInt32();
            }
        }

        cursor = page.GetProperty("next_cursor").ValueKind == JsonValueKind.String ? page.GetProperty("next_cursor").GetString() : null;
    }
    while (cursor is not null && pages < 50);

    foreach (var list in lists)
    {
        var expected = totals.TryGetValue(list, out var t) ? t : seen[list];
        Line($"| | {tool}: {list} over {pages} pages | | | | {seen[list]} rows of {expected} |");
        if (seen[list] != expected)
        {
            failures.Add($"{tool} {list}: {seen[list]} rows over the pages, {expected} in all");
        }
    }
}

static int Tokens(string text)
{
    var cyrillic = text.Count(c => c is >= 'Ѐ' and <= 'ӿ');
    return (int)Math.Round(cyrillic / 2.2 + (text.Length - cyrillic) / 3.2);
}

static string Show(object? value) => value switch
{
    string text => $"\"{text}\"",
    bool flag => flag ? "true" : "false",
    IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
    _ => "null",
};

static string Shorten(string text, int length) => text.Length <= length ? text : text[..length] + "…";

void Line(string text = "")
{
    report.AppendLine(text);
    Console.WriteLine(text);
}

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
