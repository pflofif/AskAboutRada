// Screenshots of site pages in a headless Chromium (Edge or Chrome already on the machine), driven over the
// DevTools protocol with nothing but the base library: no browser download, no packages.
// For each page, width and colour scheme it saves the page in tiles and reports content wider than the screen.
//
//   dotnet run tools/screenshots.cs -- --web http://localhost:5290 --out shots home=/ bill=/bills/5599
//   options: --widths 1280,390  --themes light,dark  --tile 1600  --tiles 4  --browser <path to msedge/chrome>

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

var web = "http://localhost:5290";
var outDir = "shots";
var widths = new[] { 1280, 390 };
var themes = new[] { "light", "dark" };
var tile = 1600;
var maxTiles = 4;
string? browser = null;
var pages = new List<(string Name, string Path)>();

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--web": web = args[++i].TrimEnd('/'); break;
        case "--out": outDir = args[++i]; break;
        case "--widths": widths = [.. args[++i].Split(',').Select(Number)]; break;
        case "--themes": themes = args[++i].Split(','); break;
        case "--tile": tile = Number(args[++i]); break;
        case "--tiles": maxTiles = Number(args[++i]); break;
        case "--browser": browser = args[++i]; break;
        default:
            var eq = args[i].IndexOf('=');
            pages.Add(eq > 0 ? (args[i][..eq], args[i][(eq + 1)..]) : (args[i].Trim('/').Replace('/', '_'), args[i]));
            break;
    }
}

string[] knownBrowsers =
[
    @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    @"C:\Program Files\Google\Chrome\Application\chrome.exe",
    "/usr/bin/chromium", "/usr/bin/google-chrome", "/usr/bin/microsoft-edge",
];
browser ??= knownBrowsers.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("No Chromium browser found; pass --browser.");

Directory.CreateDirectory(outDir);
var profile = Path.Combine(Path.GetTempPath(), "rada-screenshots-" + Guid.NewGuid().ToString("N"));
const int Port = 9333;
using var process = Process.Start(new ProcessStartInfo(browser,
    $"--headless=new --remote-debugging-port={Port} --user-data-dir=\"{profile}\" --no-first-run " +
    "--no-default-browser-check --hide-scrollbars --disable-extensions about:blank")
{ UseShellExecute = false, RedirectStandardError = true })!;

try
{
    using var http = new HttpClient();
    string? socketUrl = null;
    for (var attempt = 0; socketUrl is null && attempt < 50; attempt++)
    {
        try
        {
            var targets = JsonNode.Parse(await http.GetStringAsync($"http://127.0.0.1:{Port}/json/list"))!.AsArray();
            socketUrl = targets.FirstOrDefault(t => (string?)t!["type"] == "page")?["webSocketDebuggerUrl"]?.GetValue<string>();
        }
        catch (HttpRequestException) { }
        if (socketUrl is null) await Task.Delay(200);
    }
    if (socketUrl is null) throw new InvalidOperationException("The browser did not open its DevTools endpoint.");

    await using var cdp = await Cdp.Connect(new Uri(socketUrl));
    await cdp.Send("Page.enable");

    Console.WriteLine("| Page | Width | Theme | Height | Tiles | Wider than the screen |");
    Console.WriteLine("|---|---|---|---|---|---|");
    foreach (var width in widths)
    {
        var mobile = width < 600;
        await cdp.Send("Emulation.setDeviceMetricsOverride", new JsonObject
        {
            ["width"] = width, ["height"] = mobile ? 844 : 900, ["deviceScaleFactor"] = 1, ["mobile"] = mobile,
        });
        foreach (var theme in themes)
        {
            await cdp.Send("Emulation.setEmulatedMedia", new JsonObject
            {
                ["features"] = new JsonArray(new JsonObject { ["name"] = "prefers-color-scheme", ["value"] = theme }),
            });
            foreach (var (name, path) in pages)
            {
                var loaded = cdp.WaitFor("Page.loadEventFired");
                await cdp.Send("Page.navigate", new JsonObject { ["url"] = web + path });
                await loaded;

                // On a phone the layout viewport grows with content that does not fit, so the screen is clientWidth.
                var probe = await cdp.Evaluate("""
                    (() => {
                      const screen = document.documentElement.clientWidth;
                      const sticksOut = e => e.getBoundingClientRect().right > screen + 1;
                      return JSON.stringify({
                        height: document.documentElement.scrollHeight,
                        scrollWidth: document.documentElement.scrollWidth,
                        wide: [...document.querySelectorAll('body *')]
                          .filter(e => sticksOut(e) && ![...e.children].some(sticksOut))
                          .slice(0, 4)
                          .map(e => e.tagName.toLowerCase() + (e.className ? '.' + e.className : '') + ' ' + Math.round(e.getBoundingClientRect().right) + 'px')
                      });
                    })()
                    """);
                var info = JsonNode.Parse(probe)!;
                var height = (int)info["height"]!;
                var tiles = Math.Min(maxTiles, (height + tile - 1) / tile);
                for (var t = 0; t < tiles; t++)
                {
                    var shot = await cdp.Send("Page.captureScreenshot", new JsonObject
                    {
                        ["format"] = "png",
                        ["captureBeyondViewport"] = true,
                        ["clip"] = new JsonObject
                        {
                            ["x"] = 0, ["y"] = t * tile, ["width"] = width,
                            ["height"] = Math.Min(tile, height - t * tile), ["scale"] = 1,
                        },
                    });
                    await File.WriteAllBytesAsync(Path.Combine(outDir, $"{name}-{width}-{theme}-{t + 1}.png"),
                        Convert.FromBase64String((string)shot["data"]!));
                }
                var wide = string.Join(", ", info["wide"]!.AsArray().Select(w => (string)w!));
                Console.WriteLine($"| {path} | {width} | {theme} | {height} | {tiles} | {((int)info["scrollWidth"]! > width ? $"{info["scrollWidth"]} px: {wide}" : "")} |");
            }
        }
    }
}
finally
{
    if (!process.HasExited) process.Kill(entireProcessTree: true);
    await process.WaitForExitAsync();
    try { Directory.Delete(profile, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
}

static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

/// <summary>A minimal DevTools protocol client: commands by id, events by name.</summary>
sealed class Cdp : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode>> _calls = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _events = new();
    private readonly CancellationTokenSource _stop = new();
    private Task _reader = Task.CompletedTask;
    private int _id;

    public static async Task<Cdp> Connect(Uri url)
    {
        var cdp = new Cdp();
        await cdp._socket.ConnectAsync(url, CancellationToken.None);
        cdp._reader = cdp.Read();
        return cdp;
    }

    public async Task<JsonNode> Send(string method, JsonObject? parameters = null)
    {
        var id = Interlocked.Increment(ref _id);
        var call = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        _calls[id] = call;
        var message = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JsonObject() };
        await _socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
        return await call.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    public Task WaitFor(string eventName)
    {
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _events[eventName] = waiter;
        return waiter.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    public async Task<string> Evaluate(string expression)
    {
        var result = await Send("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["returnByValue"] = true });
        return (string)result["result"]!["value"]!;
    }

    private async Task Read()
    {
        var buffer = new byte[1 << 16];
        using var message = new MemoryStream();
        while (!_stop.IsCancellationRequested)
        {
            WebSocketReceiveResult part;
            try { part = await _socket.ReceiveAsync(buffer, _stop.Token); }
            catch (OperationCanceledException) { return; }
            catch (WebSocketException) { return; }
            if (part.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, part.Count);
            if (!part.EndOfMessage) continue;

            var node = JsonNode.Parse(message.ToArray())!;
            message.SetLength(0);
            if (node["id"] is { } id && _calls.TryRemove((int)id, out var call))
            {
                if (node["error"] is { } error) call.SetException(new InvalidOperationException(error.ToJsonString()));
                else call.SetResult(node["result"]!);
            }
            else if (node["method"] is { } method && _events.TryRemove((string)method!, out var waiter))
            {
                waiter.SetResult();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _reader; } catch (OperationCanceledException) { }
        _socket.Dispose();
        _stop.Dispose();
    }
}
