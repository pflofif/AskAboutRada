using System.ComponentModel;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rada.Core.Mcp;

namespace Rada.Mcp.Tools;

/// <summary>What the data is and how far it can be trusted.</summary>
[McpServerToolType]
internal sealed class CoverageTools(McpData data, IOptions<McpSettings> settings)
{
    [McpServerTool(Name = "get_coverage", Title = "Sources, coverage and rules", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(CoverageAnswer))]
    [Description("""
        Where the data comes from and how far it can be trusted: the sources and their versions, the period of transcripts and of votes, how much there is, the rules behind factions and "against the faction majority", what the model's conclusions are, the licences, and where to report an error.
        """)]
    public async Task<CallToolResult> GetCoverage(CancellationToken cancellationToken = default)
    {
        var info = await data.InfoAsync(cancellationToken);
        var (counts, analyses) = await data.CountsAsync(cancellationToken);
        return McpResults.Ok(CoverageProjection.Coverage(info, counts, analyses, settings.Value.ServeModelConclusions), McpJson.Answers.CoverageAnswer);
    }
}
