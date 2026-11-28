extern alias mcp;

using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Npgsql;
using McpProgram = mcp::Program;

namespace Rada.Mcp.Tests;

/// <summary>
/// The MCP server over a database built from the fixtures by every pipeline stage, the speeches of 5599 analysed by
/// the echo model. Two hosts: the default one, and one that serves the model's conclusions. Requires Docker.
/// </summary>
public sealed class McpFixture : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");

    public NpgsqlDataSource Database { get; private set; } = null!;

    public WebApplicationFactory<McpProgram> Server { get; private set; } = null!;

    public WebApplicationFactory<McpProgram> ServerWithConclusions { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        Database = await _postgres.CreateMigratedDatabaseAsync();
        await FixturePipeline.RunAsync(Database, _review, analyse: true);
        // The tools' own tests make many calls a minute from one address; the guards are tested on hosts of their own.
        Server = Host(Unlimited);
        ServerWithConclusions = Host([.. Unlimited, ("Mcp:ServeModelConclusions", "true")]);
    }

    private static readonly (string, string)[] Unlimited = [("Mcp:Limits:CallsPerMinute", "100000"), ("Mcp:Limits:CallsPerMinutePerAddress", "100000")];

    public WebApplicationFactory<McpProgram> Host(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<McpProgram>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:rada", Database.ConnectionString);
            foreach (var (key, value) in settings)
            {
                host.UseSetting(key, value);
            }
        });

    /// <summary>An MCP client of the SDK over the host's in-memory HTTP handler.</summary>
    public static async Task<McpClient> ConnectAsync(WebApplicationFactory<McpProgram> server)
    {
        var http = server.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(http.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            http, NullLoggerFactory.Instance, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, loggerFactory: NullLoggerFactory.Instance);
    }

    public async Task DisposeAsync()
    {
        await Server.DisposeAsync();
        await ServerWithConclusions.DisposeAsync();
        await Database.DisposeAsync();
        await _postgres.DisposeAsync();
        _review.Delete(recursive: true);
    }
}

/// <summary>A tool's answer as a client gets it: the text, its size, and the JSON parsed.</summary>
public sealed record ToolAnswer(CallToolResult Result, string Text)
{
    public JsonElement Json { get; } = JsonElement.Parse(Text);

    public int Bytes => System.Text.Encoding.UTF8.GetByteCount(Text);

    public bool IsError => Result.IsError == true;

    public static ToolAnswer Of(CallToolResult result) =>
        new(result, string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
}

/// <summary>One database and one pair of hosts for every test class of the server: building the fixtures' database takes most of the time.</summary>
[CollectionDefinition(Name)]
public sealed class McpServerGroup : ICollectionFixture<McpFixture>
{
    public const string Name = "mcp";
}
