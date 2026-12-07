using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Rada.Data;

/// <summary>How the processes and the tests get <see cref="RadaDbContext"/>.</summary>
public static class RadaDatabase
{
    /// <summary>
    /// A pooled factory of contexts on the <see cref="NpgsqlDataSource"/> already registered (Aspire's
    /// <c>AddNpgsqlDataSource</c>), so the context keeps the data source's options: the MCP server's read-only session and
    /// statement timeout, <c>jit=off</c>. Stores are singletons and create a context per call.
    /// </summary>
    public static IServiceCollection AddRadaDbContext(this IServiceCollection services) =>
        services.AddPooledDbContextFactory<RadaDbContext>((provider, options) => Configure(options, provider.GetRequiredService<NpgsqlDataSource>()));

    /// <summary>The same factory without a container, for tests and tools.</summary>
    public static IDbContextFactory<RadaDbContext> CreateContextFactory(NpgsqlDataSource dataSource)
    {
        var options = new DbContextOptionsBuilder<RadaDbContext>();
        Configure(options, dataSource);
        return new PooledDbContextFactory<RadaDbContext>(options.Options);
    }

    private static void Configure(DbContextOptionsBuilder options, NpgsqlDataSource dataSource) =>
        options.UseNpgsql(dataSource).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
}
