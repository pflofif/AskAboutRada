using System.Text.Json;
using System.Text.RegularExpressions;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tests;

/// <summary>
/// The plugin (plugins/askaboutrada) against the server it wraps: its manifests agree, its skill names only tools the
/// server has and every tool it has, and it is written for the contract the server states. The plugin is text, so a
/// renamed tool or a raised contract would otherwise reach users without a failing build (docs/en/plans/plugin.md).
/// </summary>
[Trait("Category", "Integration")]
[Collection(McpServerGroup.Name)]
public sealed partial class PluginTests(McpFixture fixture)
{
    private static readonly DirectoryInfo Repository = FindRepository();
    private static readonly string Plugin = Path.Combine(Repository.FullName, "plugins", "askaboutrada");
    private static readonly string Skill = File.ReadAllText(Path.Combine(Plugin, "skills", "ask", "SKILL.md"));

    [Fact]
    public void The_marketplace_lists_the_plugin_from_its_folder_under_the_same_name()
    {
        using var marketplace = Json(Path.Combine(Repository.FullName, ".claude-plugin", "marketplace.json"));
        using var plugin = Json(Path.Combine(Plugin, ".claude-plugin", "plugin.json"));

        var entry = Assert.Single(marketplace.RootElement.GetProperty("plugins").EnumerateArray());
        Assert.Equal("askaboutrada", plugin.RootElement.GetProperty("name").GetString());
        Assert.Equal(plugin.RootElement.GetProperty("name").GetString(), entry.GetProperty("name").GetString());
        Assert.Equal("./plugins/askaboutrada", entry.GetProperty("source").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", plugin.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public void The_plugin_connects_to_an_mcp_endpoint_over_http()
    {
        using var mcp = Json(Path.Combine(Plugin, ".mcp.json"));

        var server = mcp.RootElement.GetProperty("mcpServers").GetProperty("rada");
        Assert.Equal("http", server.GetProperty("type").GetString());
        Assert.EndsWith("/mcp}", server.GetProperty("url").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_skill_names_every_tool_of_the_server_and_no_other()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.ServerWithConclusions);
        var tools = (await client.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal).ToList();

        var named = ToolName().Matches(Skill).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();

        Assert.Equal(tools, named);
    }

    [Fact]
    public void The_skill_is_written_for_the_contract_the_server_states_and_for_its_own_version()
    {
        using var plugin = Json(Path.Combine(Plugin, ".claude-plugin", "plugin.json"));

        Assert.Contains($"`data.contract` {McpTerms.Contract}", Skill, StringComparison.Ordinal);
        Assert.Contains($"`plugin {plugin.RootElement.GetProperty("version").GetString()}`", Skill, StringComparison.Ordinal);
    }

    [Fact]
    public void The_plugin_folder_ships_only_the_plugin_and_its_eval_cases()
    {
        var entries = Directory.EnumerateFileSystemEntries(Plugin).Select(Path.GetFileName).Order(StringComparer.Ordinal);

        Assert.Equal([".claude-plugin", ".mcp.json", "evals", "skills"], entries);
    }

    private static JsonDocument Json(string path) => JsonDocument.Parse(File.ReadAllText(path));

    private static DirectoryInfo FindRepository()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AskAboutRada.slnx")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new InvalidOperationException("The repository root (AskAboutRada.slnx) is not above the test binaries.");
    }

    /// <summary>A tool named in backquotes, alone or as a call: `get_bill` or `get_bill(number)`.</summary>
    [GeneratedRegex(@"`((?:get|search|check)_[a-z_]+)[`(]")]
    private static partial Regex ToolName();
}
