using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Rada.AppHost.Tests;

/// <summary>The MCP server in the application model, built without starting anything.</summary>
public sealed class McpResourceTests
{
    private const string ServeModelConclusions = "Mcp__ServeModelConclusions";

    [Fact]
    public async Task The_mcp_server_reads_the_database_and_hides_the_model_conclusions_by_default()
    {
        var environment = await McpEnvironmentAsync([]);

        Assert.Contains("ConnectionStrings__rada", environment.Keys);
        Assert.False(environment.ContainsKey(ServeModelConclusions));
    }

    [Fact]
    public async Task The_demo_switch_offers_the_model_conclusions_to_claude()
    {
        var environment = await McpEnvironmentAsync(["--Demo", "true"]);

        Assert.Equal("true", environment[ServeModelConclusions]);
    }

    [Fact]
    public async Task The_mcp_server_listens_on_a_fixed_external_port_for_claude_code()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Rada_AppHost>([]);
        var mcp = appHost.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "mcp");

        var http = mcp.Annotations.OfType<EndpointAnnotation>().Single(endpoint => endpoint.Name == "http");

        Assert.True(http.IsExternal);
        Assert.Equal(5300, http.Port);
    }

    private static async Task<Dictionary<string, string>> McpEnvironmentAsync(string[] args)
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Rada_AppHost>(args);
        var mcp = appHost.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "mcp");
        var configuration = await ExecutionConfigurationBuilder.Create(mcp)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish), NullLogger.Instance, CancellationToken.None);
        return configuration.EnvironmentVariables.ToDictionary(variable => variable.Key, variable => variable.Value);
    }
}
