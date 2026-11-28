extern alias mcp;

using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using McpProgram = mcp::Program;

namespace Rada.Mcp.Tests;

/// <summary>The guards of a public endpoint without authentication (docs/en/plans/mcp.md §7), on raw HTTP.</summary>
[Trait("Category", "Integration")]
[Collection(McpServerGroup.Name)]
public sealed class GuardTests(McpFixture fixture)
{
    private const string ListTools = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";

    [Fact]
    public async Task A_burst_over_the_limit_of_one_address_gets_429_and_never_an_error_of_the_server()
    {
        await using var server = fixture.Host(("Mcp:Limits:CallsPerMinutePerAddress", "3"));
        using var http = server.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
        {
            using var response = await PostAsync(http, ListTools);
            statuses.Add(response.StatusCode);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                Assert.True(response.Headers.RetryAfter is not null || response.Headers.Contains("Retry-After"));
            }
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests,
            HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task Calls_from_anthropics_addresses_share_only_the_limit_of_the_whole_server()
    {
        await using var server = fixture.Host(("Mcp:TrustForwardedHeaders", "true"), ("Mcp:Limits:CallsPerMinutePerAddress", "2"));
        using var http = server.CreateClient();

        var fromClaude = new List<HttpStatusCode>();
        var fromElsewhere = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            using var claude = await PostAsync(http, ListTools, forwardedFor: "160.79.104.10");
            fromClaude.Add(claude.StatusCode);
            using var other = await PostAsync(http, ListTools, forwardedFor: "203.0.113.5");
            fromElsewhere.Add(other.StatusCode);
        }

        Assert.All(fromClaude, status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], fromElsewhere);
    }

    [Fact]
    public async Task The_limit_of_the_whole_server_bounds_every_client_together()
    {
        await using var server = fixture.Host(("Mcp:TrustForwardedHeaders", "true"), ("Mcp:Limits:CallsPerMinute", "3"));
        using var http = server.CreateClient();

        var statuses = new List<HttpStatusCode>();
        foreach (var address in new[] { "160.79.104.10", "153.61.208.7", "160.79.111.200", "153.61.223.1" })
        {
            using var response = await PostAsync(http, ListTools, forwardedFor: address);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Theory]
    [InlineData("https://evil.example", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost:6274", HttpStatusCode.OK)]
    [InlineData(null, HttpStatusCode.OK)]
    public async Task A_browser_origin_must_be_allowed_and_no_origin_passes(string? origin, HttpStatusCode expected)
    {
        await using var server = fixture.Host(("Mcp:AllowedOrigins:0", "http://localhost:6274"));
        using var http = server.CreateClient();

        using var response = await PostAsync(http, ListTools, origin: origin);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task A_request_body_over_the_limit_gets_413()
    {
        using var http = fixture.Server.CreateClient();
        var padding = new string('x', 70 * 1024);

        using var response = await PostAsync(http, $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_pad":"{{{padding}}}"}}""");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("/alive")]
    [InlineData("/health")]
    public async Task The_probes_answer_outside_development_too(string path)
    {
        await using var server = fixture.Host().WithWebHostBuilder(host => host.UseEnvironment("Production"));
        using var http = server.CreateClient();

        using var response = await http.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_server_connects_to_the_database_read_only()
    {
        var dataSource = fixture.Server.Services.GetRequiredService<NpgsqlDataSource>();

        await using (var show = dataSource.CreateCommand("SHOW default_transaction_read_only"))
        {
            Assert.Equal("on", await show.ExecuteScalarAsync());
        }

        await using var write = dataSource.CreateCommand("DELETE FROM bill_pages");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, refused.SqlState);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient http, string body, string? origin = null, string? forwardedFor = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-06-18");
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (forwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        return await http.SendAsync(request);
    }
}
