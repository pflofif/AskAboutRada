using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;
using Rada.Data.Migrations.Legacy;

namespace Rada.Data.Migrations;

/// <summary>
/// Brings a database to the schema of this build with EF Core's migrations, under an advisory lock. A database built
/// by the SQL migrations that came before EF Core is adopted first: if it holds exactly those migrations, unchanged,
/// the baseline is recorded as applied without running, since the database already has its schema
/// (docs/en/plans/ef-core.md §4, step 2). A database with migrations this build does not know is refused.
/// </summary>
public sealed partial class DatabaseMigrator(IDbContextFactory<RadaDbContext> contexts, ILogger<DatabaseMigrator> logger)
{
    // The key of the SQL migrator before EF Core, so the two never run at once on one database.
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
            var legacy = await ReadLegacyAsync(connection, cancellationToken);

            // EF Core reads its history table before it creates it, and logs the failed query as an error: create it first.
            var history = context.GetService<IHistoryRepository>();
            await ExecuteAsync(connection, history.GetCreateIfNotExistsScript(), cancellationToken);
            var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
            if (legacy is not null && !applied.Contains(BaselineId))
            {
                await ExecuteAsync(connection, history.GetInsertScript(new HistoryRow(BaselineId, ProductInfo.GetVersion())), cancellationToken);
                applied.Add(BaselineId);
                LogAdopted(logger, legacy.Count, BaselineId);
            }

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

    /// <summary>
    /// The SQL migrations of a database they built, checked to be exactly the ones the baseline replaces; null for a
    /// database they did not build. Their table stays as it is: the history of the database.
    /// </summary>
    private static async Task<IReadOnlyList<LegacyMigration>?> ReadLegacyAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (!await ExistsAsync(connection, "SELECT to_regclass('public.schema_migrations') IS NOT NULL", cancellationToken))
        {
            return null;
        }

        var applied = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand("SELECT version, checksum FROM schema_migrations", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                applied[reader.GetString(0)] = reader.GetString(1);
            }
        }

        var legacy = LegacyMigrationCatalog.Load();
        var missing = legacy.FirstOrDefault(m => !applied.ContainsKey(m.Version));
        if (missing is not null)
        {
            throw new InvalidOperationException(
                $"The database lacks the SQL migration {missing.Version}_{missing.Name}. Apply the SQL migrations with a build before EF Core first.");
        }

        var changed = legacy.FirstOrDefault(m => !string.Equals(applied[m.Version], m.Checksum, StringComparison.Ordinal));
        if (changed is not null)
        {
            throw new InvalidOperationException(
                $"The SQL migration {changed.Version}_{changed.Name} in the database differs from the one the baseline replaces.");
        }

        var extra = applied.Keys.FirstOrDefault(version => legacy.All(m => m.Version != version));
        if (extra is not null)
        {
            throw new InvalidOperationException(
                $"The database has SQL migration {extra}, which the baseline does not replace. Is the database newer than the code?");
        }

        return legacy;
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Adopted a database built by {Count} SQL migrations: {Baseline} recorded as applied")]
    private static partial void LogAdopted(ILogger logger, int count, string baseline);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied migration {Id}")]
    private static partial void LogApplied(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema is up to date ({Count} migrations)")]
    private static partial void LogUpToDate(ILogger logger, int count);
}
