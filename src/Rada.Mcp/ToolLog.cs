using System.Diagnostics;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Rada.Mcp;

/// <summary>
/// One log line per tool call: the tool, the time, the size of the answer and whether it failed. Never the arguments:
/// free text a user typed stays out of the logs.
/// </summary>
public static partial class ToolLog
{
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            var started = Stopwatch.GetTimestamp();
            var result = await next(context, cancellationToken);
            var logger = context.Services?.GetService<ILogger<McpData>>();
            if (logger is not null)
            {
                var bytes = result.Content.OfType<TextContentBlock>().Sum(block => System.Text.Encoding.UTF8.GetByteCount(block.Text));
                var tool = context.Params?.Name ?? "?";
                var milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Called(logger, tool, milliseconds, bytes, result.IsError == true);
            }

            return result;
        };

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Tool {Tool} answered in {Milliseconds:F0} ms, {Bytes} bytes, error: {IsError}")]
    private static partial void Called(ILogger logger, string tool, double milliseconds, int bytes, bool isError);
}
