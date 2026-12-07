using System.Reflection;
using ModelContextProtocol.AspNetCore;
using Rada.Data;
using Rada.Data.Mcp;
using Rada.Data.Pages;
using Rada.Mcp;
using Rada.Mcp.Tools;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
// Read-only by construction: the session refuses writes, and every query is short (docs/en/plans/mcp.md §7). JIT
// compilation costs more than it saves on such queries.
builder.AddNpgsqlDataSource("rada", configureDataSourceBuilder: dataSource => dataSource.ConnectionStringBuilder.Options =
    "-c jit=off -c default_transaction_read_only=on -c statement_timeout=5000");
builder.Services.AddRadaDbContext();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<PagesStore>();
builder.Services.AddSingleton<McpStore>();
builder.Services.AddSingleton<McpData>();

var settings = builder.Configuration.GetSection("Mcp").Get<McpSettings>() ?? new McpSettings();
builder.Services.Configure<McpSettings>(builder.Configuration.GetSection("Mcp"));
builder.AddMcpGuards(settings);

var mcp = builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "askaboutrada",
            Title = "AskAboutRada",
            Version = typeof(McpData).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0",
            Description = "How Ukraine's Verkhovna Rada debated and voted on bills: facts with sources, from ParlaMint-UA and the Rada's open data.",
        };
        options.ServerInstructions = ServerInstructions.Text;
    })
    // Stateless: no session, no GET stream, every POST answered on its own, so any replica can answer and the server
    // can scale to zero (docs/en/plans/mcp.md §2).
    .WithHttpTransport(transport => transport.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<BillTools>(McpResults.ToolOptions)
    .WithTools<VoteTools>(McpResults.ToolOptions)
    .WithTools<DeputyTools>(McpResults.ToolOptions)
    .WithTools<SpeechTools>(McpResults.ToolOptions)
    .WithTools<CoverageTools>(McpResults.ToolOptions)
    .WithTools<CheckTools>(McpResults.ToolOptions)
    .WithRequestFilters(filters => filters.AddCallToolFilter(ToolLog.Filter));
if (settings.ServeModelConclusions)
{
    mcp.WithTools<ConclusionTools>(McpResults.ToolOptions);
}

var app = builder.Build();

app.UseMcpGuards(settings);
app.MapMcpEndpoints();

app.Run();

/// <summary>The entry point; public so that tests can host the server.</summary>
public partial class Program;
