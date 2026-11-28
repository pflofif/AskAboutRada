using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using IPNetwork = System.Net.IPNetwork;

namespace Rada.Mcp;

/// <summary>
/// The guards of a public endpoint without authentication (docs/en/plans/mcp.md §7): rate and concurrency limits,
/// the size of a request, a timeout, the <c>Origin</c> check, and health probes in every environment.
/// </summary>
public static partial class McpGuards
{
    public const string Endpoint = "/mcp";

    private const string TimeoutPolicy = "mcp";

    public static WebApplicationBuilder AddMcpGuards(this WebApplicationBuilder builder, McpSettings settings)
    {
        var limits = settings.Limits;
        var shared = limits.SharedRanges.Select(range => IPNetwork.Parse(range)).ToArray();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(context => IsMcp(context)
                    ? RateLimitPartition.GetTokenBucketLimiter("all", _ => PerMinute(limits.CallsPerMinute))
                    : RateLimitPartition.GetNoLimiter("other")),
                PartitionedRateLimiter.Create<HttpContext, string>(context => IsMcp(context) && Address(context) is var address && !Shared(address, shared)
                    ? RateLimitPartition.GetTokenBucketLimiter(address?.ToString() ?? "unknown", _ => PerMinute(limits.CallsPerMinutePerAddress))
                    : RateLimitPartition.GetNoLimiter("other")),
                PartitionedRateLimiter.Create<HttpContext, string>(context => IsMcp(context)
                    ? RateLimitPartition.GetConcurrencyLimiter("all", _ => new ConcurrencyLimiterOptions
                    {
                        PermitLimit = limits.Concurrent,
                        QueueLimit = limits.Concurrent * 2,
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    })
                    : RateLimitPartition.GetNoLimiter("other")));
        });
        builder.Services.AddRequestTimeouts(options => options.AddPolicy(TimeoutPolicy, TimeSpan.FromSeconds(limits.TimeoutSeconds)));
        if (settings.TrustForwardedHeaders)
        {
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
            });
        }

        return builder;
    }

    /// <summary>The middleware in order, before the endpoint is mapped.</summary>
    public static WebApplication UseMcpGuards(this WebApplication app, McpSettings settings)
    {
        if (settings.TrustForwardedHeaders)
        {
            app.UseForwardedHeaders();
        }

        var allowed = settings.AllowedOrigins.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var maxBytes = settings.Limits.MaxRequestBytes;
        app.Use(async (context, next) =>
        {
            if (IsMcp(context))
            {
                // The specification: an Origin header that is present and not allowed MUST get 403 (DNS rebinding).
                if (context.Request.Headers.Origin is [var origin, ..] && !string.IsNullOrEmpty(origin) && !allowed.Contains(origin))
                {
                    OriginRefused(app.Logger);
                    await Refuse(context, StatusCodes.Status403Forbidden, "Origin not allowed.");
                    return;
                }

                if (context.Request.ContentLength > maxBytes)
                {
                    await Refuse(context, StatusCodes.Status413PayloadTooLarge, "Request too large.");
                    return;
                }

                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                {
                    size.MaxRequestBodySize = maxBytes;
                }
            }

            await next(context);
        });
        app.UseRateLimiter();
        app.UseRequestTimeouts();
        return app;
    }

    /// <summary>The MCP endpoint with its timeout, and the probes the platform calls, in every environment.</summary>
    public static WebApplication MapMcpEndpoints(this WebApplication app)
    {
        app.MapMcp(Endpoint).WithRequestTimeout(TimeoutPolicy);
        // Liveness is the process alone; health includes the database. Both answer only Healthy or Unhealthy.
        app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
        app.MapHealthChecks("/health");
        return app;
    }

    private static bool IsMcp(HttpContext context) => context.Request.Path.StartsWithSegments(Endpoint, StringComparison.OrdinalIgnoreCase);

    private static IPAddress? Address(HttpContext context) => context.Connection.RemoteIpAddress is { IsIPv4MappedToIPv6: true } mapped
        ? mapped.MapToIPv4()
        : context.Connection.RemoteIpAddress;

    private static bool Shared(IPAddress? address, IPNetwork[] ranges) => address is not null && ranges.Any(range => range.Contains(address));

    private static TokenBucketRateLimiterOptions PerMinute(int calls) => new()
    {
        TokenLimit = calls,
        TokensPerPeriod = calls,
        ReplenishmentPeriod = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    /// <summary>A refusal as a JSON-RPC error without an id, which the specification allows in the body.</summary>
    private static Task Refuse(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync($$$"""{"jsonrpc":"2.0","error":{"code":-32000,"message":"{{{message}}}"}}""");
    }

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Refused a request to /mcp from a browser origin that is not allowed")]
    private static partial void OriginRefused(ILogger logger);
}
