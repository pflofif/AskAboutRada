namespace Rada.Mcp;

/// <summary>The <c>Mcp</c> section of the configuration.</summary>
public sealed class McpSettings
{
    /// <summary>
    /// Offer get_model_conclusions. Off by default, like the site's Site:ShowModelConclusions, until a person has
    /// measured the quality of the model's reading (docs/en/plans/mcp.md §10); the AppHost's demo switch turns it on.
    /// </summary>
    public bool ServeModelConclusions { get; set; }

    /// <summary>
    /// Browser origins allowed to call the server. A request without <c>Origin</c> (Claude's servers, Claude Code, the
    /// Messages API) always passes; one with an origin not listed here gets 403, as the MCP specification requires.
    /// </summary>
    public IReadOnlyList<string> AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Behind a proxy that terminates TLS (Container Apps' ingress), take the client's address from
    /// <c>X-Forwarded-For</c>. Off when the server is reached directly, where the header could be forged.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; }

    public McpLimits Limits { get; set; } = new();
}

/// <summary>
/// What protects the budget of a public server without authentication (docs/en/plans/mcp.md §7). Requests from
/// claude.ai and the Messages API all come from Anthropic's few addresses, so a limit per address would throttle every
/// Claude user together: the global limits bound the whole server, the per-address limit applies only outside
/// Anthropic's ranges.
/// </summary>
public sealed class McpLimits
{
    /// <summary>Calls to /mcp a minute, all clients together.</summary>
    public int CallsPerMinute { get; set; } = 120;

    /// <summary>Calls to /mcp a minute from one address outside Anthropic's ranges.</summary>
    public int CallsPerMinutePerAddress { get; set; } = 30;

    /// <summary>Calls answered at the same time; more wait in a short queue.</summary>
    public int Concurrent { get; set; } = 8;

    /// <summary>The largest request body, in bytes: a tool call is a few hundred.</summary>
    public long MaxRequestBytes { get; set; } = 64 * 1024;

    /// <summary>The longest a call may take before it is cancelled.</summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>Anthropic's outbound addresses (platform.claude.com/docs/en/api/ip-addresses, read on 2026-11-28).</summary>
    public IReadOnlyList<string> SharedRanges { get; set; } = ["160.79.104.0/21", "153.61.208.0/20"];
}
