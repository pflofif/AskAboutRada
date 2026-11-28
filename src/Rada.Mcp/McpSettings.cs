namespace Rada.Mcp;

/// <summary>The <c>Mcp</c> section of the configuration.</summary>
public sealed class McpSettings
{
    /// <summary>
    /// Offer get_model_conclusions. Off by default, like the site's Site:ShowModelConclusions, until a person has
    /// measured the quality of the model's reading (docs/en/plans/mcp.md §10); the AppHost's demo switch turns it on.
    /// </summary>
    public bool ServeModelConclusions { get; set; }
}
