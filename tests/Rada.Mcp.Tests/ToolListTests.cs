namespace Rada.Mcp.Tests;

[Trait("Category", "Integration")]
[Collection(McpServerGroup.Name)]
public sealed class ToolListTests(McpFixture fixture)
{
    private static readonly string[] FactTools =
    [
        "check_answer", "get_bill", "get_coverage", "get_debate", "get_deputy", "get_deputy_votes", "get_speech", "get_vote", "search_bills", "search_deputies", "search_speeches",
    ];

    [Fact]
    public async Task The_server_lists_the_fact_tools_and_hides_the_model_conclusions_by_default()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.Server);

        var tools = await client.ListToolsAsync();

        Assert.Equal(FactTools, tools.Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_conclusions_switch_adds_the_model_conclusions_tool()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.ServerWithConclusions);

        var tools = await client.ListToolsAsync();

        Assert.Equal(FactTools.Append("get_model_conclusions").Order(StringComparer.Ordinal), tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.StartsWith("MODEL CONCLUSIONS, NOT FACTS", tools.Single(t => t.Name == "get_model_conclusions").Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_tool_is_titled_read_only_idempotent_not_destructive_and_closed_world()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.ServerWithConclusions);

        foreach (var tool in await client.ListToolsAsync())
        {
            var annotations = tool.ProtocolTool.Annotations;
            Assert.NotNull(annotations);
            Assert.False(string.IsNullOrWhiteSpace(annotations.Title), tool.Name);
            Assert.True(annotations.ReadOnlyHint, tool.Name);
            Assert.True(annotations.IdempotentHint, tool.Name);
            Assert.False(annotations.DestructiveHint, tool.Name);
            Assert.False(annotations.OpenWorldHint, tool.Name);
            Assert.True(tool.Name.Length < 64, tool.Name);
        }
    }

    [Fact]
    public async Task Every_tool_declares_described_snake_case_arguments_and_no_output_schema_a_client_could_reject()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.ServerWithConclusions);

        foreach (var tool in await client.ListToolsAsync())
        {
            var input = tool.ProtocolTool.InputSchema;
            if (input.TryGetProperty("properties", out var properties))
            {
                foreach (var argument in properties.EnumerateObject())
                {
                    Assert.Matches("^[a-z]+(_[a-z]+)*$", argument.Name);
                    Assert.True(argument.Value.TryGetProperty("description", out _), $"{tool.Name}.{argument.Name} has no description");
                }
            }

            // Claude Code validates structuredContent against an output schema and fails the call on a mismatch (seen
            // on 2026-11-28 with a schema derived from the answer types): the tools declare none.
            Assert.Null(tool.ProtocolTool.OutputSchema);
        }
    }

    [Fact]
    public async Task The_limits_of_the_arguments_are_in_the_input_schema()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.Server);

        var search = (await client.ListToolsAsync()).Single(t => t.Name == "search_bills").ProtocolTool.InputSchema.GetProperty("properties");

        Assert.Equal(100, search.GetProperty("query").GetProperty("maxLength").GetInt32());
        Assert.Equal(10, search.GetProperty("limit").GetProperty("maximum").GetInt32());
    }

    [Fact]
    public async Task The_server_gives_its_instructions_within_what_claude_code_keeps()
    {
        await using var client = await McpFixture.ConnectAsync(fixture.Server);

        Assert.NotNull(client.ServerInstructions);
        Assert.InRange(client.ServerInstructions.Length, 500, 4_096);
        Assert.Contains("for_means", client.ServerInstructions, StringComparison.Ordinal);
        Assert.Equal("askaboutrada", client.ServerInfo?.Name);
    }

    [Fact]
    public async Task Get_on_the_endpoint_is_not_allowed_on_a_stateless_server()
    {
        using var http = fixture.Server.CreateClient();

        using var response = await http.GetAsync("/mcp");

        Assert.Equal(System.Net.HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}
