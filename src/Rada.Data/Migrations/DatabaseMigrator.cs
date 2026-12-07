using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Rada.Data.Migrations;

/// <summary>
/// Brings a database to the schema of this build with EF Core's migrations, under an advisory lock. A database with
/// migrations this build does not know is refused, and so is one the SQL migrations before EF Core built and no build
/// adopted (docs/en/plans/ef-core.md).
/// </summary>
public sealed partial class DatabaseMigrator(IDbContextFactory<RadaDbContext> contexts, ILogger<DatabaseMigrator> logger)
{
    // The key of the SQL migrator before EF Core, so the two never ran at once on one database.
    private const long AdvisoryLockKey = 0x5241_4441_4D49_47; // "RADAMIG"

    /// <summary>The migration that creates the schema the SQL migrations 0001–0010 built.</summary>
    public static readonly string BaselineId = typeof(Baseline).GetCustomAttribute<MigrationAttribute>()!.Id;

    /// <summary>Applies pending migrations and returns their ids.</summary>
    public async Task<IReadOnlyList<string>> ApplyAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        await ExecuteAsync(connection, $"SELECT pg_advisory_lock({AdvisoryLockKey})", cancellationToken);
        try
        {
            // Checked before anything is written, so a refused database stays as it was.
            if (await ExistsAsync(connection, "SELECT to_regclass('public.schema_migrations') IS NOT NULL", cancellationToken)
                && !(await ExistsAsync(connection, """SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL""", cancellationToken)
                     && await ExistsAsync(connection, $"""SELECT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '{BaselineId}')""", cancellationToken)))
            {
                throw new InvalidOperationException(
                    "The SQL migrations before EF Core built this database and no build adopted it. Run `migrate` with the pipeline "
                    + "at commit 129c6f6 first: it records the baseline as applied when the database holds exactly 0001–0010.");
            }

            // EF Core reads its history table before it creates it, and logs the failed query as an error: create it first.
            var history = context.GetService<IHistoryRepository>();
            await ExecuteAsync(connection, history.GetCreateIfNotExistsScript(), cancellationToken);
            var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();

            var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            var unknown = applied.Where(id => !known.Contains(id)).ToList();
            if (unknown.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The database has migration {unknown[0]}, which this build does not know. Is the database newer than the code?");
            }

            var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            await context.Database.MigrateAsync(cancellationToken);
            foreach (var id in pending)
            {
                LogApplied(logger, id);
            }

            if (pending.Count == 0)
            {
                LogUpToDate(logger, known.Count);
            }

            return pending;
        }
        finally
        {
            await ExecuteAsync(connection, $"SELECT pg_advisory_unlock({AdvisoryLockKey})", CancellationToken.None);
            await context.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> ExistsAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied migration {Id}")]
    private static partial void LogApplied(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema is up to date ({Count} migrations)")]
    private static partial void LogUpToDate(ILogger logger, int count);
}
