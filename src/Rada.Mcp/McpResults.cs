using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Rada.Core.Mcp;

namespace Rada.Mcp;

/// <summary>
/// Tool results as the server sends them: the same compact JSON in a text block and as <c>structuredContent</c>
/// (docs/en/plans/mcp.md §2: Claude Code shows the model the structured JSON, claude.ai the text), written once with
/// <see cref="McpJson"/> so that the budget is checked on the very bytes a client gets.
/// <para>
/// The tools declare no output schema, on purpose. Claude Code validates <c>structuredContent</c> against it and fails
/// the call on any mismatch, and a schema derived from the answer types cannot match: absent fields are left out
/// while the derived schema requires them, and JSON Schema's <c>date-time</c> requires an offset that the Kyiv local
/// times of the data do not have. Structured content without a schema is allowed by the specification.
/// </para>
/// </summary>
public static class McpResults
{
    /// <summary>
    /// The options the SDK binds the arguments of the tools with. The naming policy is the answers' own: the source-generated
    /// metadata takes its names from the options at run time, so without it the fields of an argument object
    /// (check_answer's <c>segment_id</c>) would not bind.
    /// </summary>
    public static JsonSerializerOptions ToolOptions { get; } = new(McpJsonUtilities.DefaultOptions)
    {
        TypeInfoResolver = JsonTypeInfoResolver.Combine(McpJson.Default, McpJsonUtilities.DefaultOptions.TypeInfoResolver),
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static CallToolResult Ok<T>(T answer, JsonTypeInfo<T> type)
    {
        var json = JsonSerializer.Serialize(answer, type);
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = json }],
            StructuredContent = JsonElement.Parse(json),
        };
    }

    /// <summary>A result the model reads as a failed call: what went wrong and what to call instead.</summary>
    public static CallToolResult Error(McpError error) => new()
    {
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(error, McpJson.Answers.McpError) }],
        IsError = true,
    };

    public static CallToolResult Invalid(string message, string? next = null) => Error(new McpError("invalid_argument", message, next));

    public static CallToolResult NotFound(string message, string? next = null) => Error(new McpError("not_found", message, next));
}
