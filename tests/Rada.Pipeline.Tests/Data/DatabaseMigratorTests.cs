using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data.Migrations;

namespace Rada.Pipeline.Tests.Data;

[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class DatabaseMigratorTests(PostgresFixture postgres)
{
    // The history table of the SQL migrations before EF Core, as the full database keeps it.
    private const string LegacyHistory = "CREATE TABLE schema_migrations (version text PRIMARY KEY, name text NOT NULL, checksum text NOT NULL)";

    [Fact]
    public async Task An_empty_database_gets_every_migration()
    {
        await using var database = await postgres.CreateDatabaseAsync();

        var applied = await Migrator(database).ApplyAsync(CancellationToken.None);

        Assert.Equal(KnownMigrations(database), applied);
        Assert.Equal(DatabaseMigrator.BaselineId, applied[0]);
        Assert.True(await ScalarAsync<bool>(database, "SELECT to_regclass('public.vote_records') IS NOT NULL"));
        Assert.False(await ScalarAsync<bool>(database, "SELECT to_regclass('public.schema_migrations') IS NOT NULL"));
    }

    [Fact]
    public async Task A_second_run_applies_nothing()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await Migrator(database).ApplyAsync(CancellationToken.None);

        Assert.Empty(await Migrator(database).ApplyAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_database_adopted_from_the_sql_migrations_is_migrated_further()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await ExecuteAsync(database, LegacyHistory);

        Assert.Empty(await Migrator(database).ApplyAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_database_the_sql_migrations_built_and_no_build_adopted_is_refused()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await ExecuteAsync(database, LegacyHistory);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync(CancellationToken.None));

        Assert.Contains("129c6f6", error.Message, StringComparison.Ordinal);
        Assert.False(await ScalarAsync<bool>(database, """SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL"""));
    }

    [Fact]
    public async Task A_database_ahead_of_the_code_is_refused()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await ExecuteAsync(database, """INSERT INTO "__EFMigrationsHistory" VALUES ('29990101000000_Later', '10.0.15')""");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync(CancellationToken.None));

        Assert.Contains("29990101000000_Later", error.Message, StringComparison.Ordinal);
    }

    private static DatabaseMigrator Migrator(NpgsqlDataSource database) => new(database.Contexts(), NullLogger<DatabaseMigrator>.Instance);

    private static List<string> KnownMigrations(NpgsqlDataSource database)
    {
        using var context = database.Contexts().CreateDbContext();
        return [.. context.Database.GetMigrations()];
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
