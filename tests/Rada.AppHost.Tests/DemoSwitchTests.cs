using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Rada.AppHost.Tests;

/// <summary>
/// The application model of the AppHost, built without starting anything: no containers, no projects.
/// </summary>
public sealed class DemoSwitchTests
{
    private const string ShowModelConclusions = "Site__ShowModelConclusions";

    [Fact]
    public async Task The_site_hides_the_model_conclusions_by_default()
    {
        var environment = await WebEnvironmentAsync([]);

        Assert.Contains("services__api__http__0", environment.Keys);
        Assert.False(environment.ContainsKey(ShowModelConclusions));
    }

    [Fact]
    public async Task The_demo_switch_shows_the_model_conclusions_on_the_site()
    {
        var environment = await WebEnvironmentAsync(["--Demo", "true"]);

        Assert.Equal("true", environment[ShowModelConclusions]);
    }

    [Fact]
    public async Task The_demo_switch_turned_off_keeps_the_model_conclusions_hidden()
    {
        var environment = await WebEnvironmentAsync(["--Demo", "false"]);

        Assert.False(environment.ContainsKey(ShowModelConclusions));
    }

    private static async Task<Dictionary<string, string>> WebEnvironmentAsync(string[] args)
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Rada_AppHost>(args);
        var web = appHost.Resources.OfType<ProjectResource>().Single(resource => resource.Name == "web");
        var configuration = await ExecutionConfigurationBuilder.Create(web)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish), NullLogger.Instance, CancellationToken.None);
        return configuration.EnvironmentVariables.ToDictionary(variable => variable.Key, variable => variable.Value);
    }
}
