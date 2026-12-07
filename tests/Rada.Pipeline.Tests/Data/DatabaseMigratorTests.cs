using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data;
using Rada.Data.Migrations;

namespace Rada.Pipeline.Tests.Data;

[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class DatabaseMigratorTests(PostgresFixture postgres)
{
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
    public async Task A_database_the_sql_migrations_built_is_adopted_with_its_data_unchanged()
    {
        await using var database = await postgres.CreateLegacyDatabaseAsync();
        await FixturePipeline.RunAsync(database, Directory.CreateTempSubdirectory("rada-adopt-"), analyse: true);
        var before = await TablesAsync(database);
        Assert.True(before["vote_records"].Rows > 0);
        Assert.True(before["arguments"].Rows > 0);

        var applied = await Migrator(database).ApplyAsync(CancellationToken.None);

        Assert.Equal(KnownMigrations(database).Skip(1), applied);
        Assert.Equal(DatabaseMigrator.BaselineId,
            await ScalarAsync<string>(database, """SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1 LIMIT 1"""));
        var after = await TablesAsync(database);
        after.Remove("__EFMigrationsHistory");
        Assert.Equal(before, after);
        Assert.Empty(await Migrator(database).ApplyAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_database_whose_sql_migration_changed_is_refused()
    {
        await using var database = await postgres.CreateLegacyDatabaseAsync();
        await ExecuteAsync(database, "UPDATE schema_migrations SET checksum = 'edited' WHERE version = '0005'");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync(CancellationToken.None));

        Assert.Contains("0005_debates", error.Message, StringComparison.Ordinal);
        Assert.False(await ScalarAsync<bool>(database, """SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL"""));
    }

    [Fact]
    public async Task A_database_missing_a_sql_migration_is_refused()
    {
        await using var database = await postgres.CreateLegacyDatabaseAsync();
        await ExecuteAsync(database, "DELETE FROM schema_migrations WHERE version = '0010'");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync(CancellationToken.None));

        Assert.Contains("0010_speech_analysis_pages", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_with_a_sql_migration_the_baseline_does_not_replace_is_refused()
    {
        await using var database = await postgres.CreateLegacyDatabaseAsync();
        await ExecuteAsync(database, "INSERT INTO schema_migrations (version, name, checksum) VALUES ('0011', 'later', 'x')");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync(CancellationToken.None));

        Assert.Contains("0011", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_ahead_of_the_code_is_refused()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await ExecuteAsync(database, """INSERT INTO "__EFMigrationsHistory" VALUES ('29990101000000_Later', '10.0.15')""");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync(CancellationToken.None));

        Assert.Contains("29990101000000_Later", error.Message, StringComparison.Ordinal);
    }

    private static DatabaseMigrator Migrator(NpgsqlDataSource database) =>
        new(RadaDatabase.CreateContextFactory(database), NullLogger<DatabaseMigrator>.Instance);

    private static List<string> KnownMigrations(NpgsqlDataSource database)
    {
        using var context = RadaDatabase.CreateContextFactory(database).CreateDbContext();
        return [.. context.Database.GetMigrations()];
    }

    /// <summary>The row count and an order-independent hash of the content of every table.</summary>
    private static async Task<Dictionary<string, (long Rows, decimal Hash)>> TablesAsync(NpgsqlDataSource database)
    {
        var tables = new List<string>();
        await using (var command = database.CreateCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'"))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var result = new Dictionary<string, (long, decimal)>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            await using var command = database.CreateCommand(
                $"""SELECT count(*), coalesce(sum(hashtextextended(x::text, 0)::numeric), 0) FROM "{table}" x""");
            await using var reader = await command.ExecuteReaderAsync();
            await reader.ReadAsync();
            result[table] = (reader.GetInt64(0), reader.GetDecimal(1));
        }

        return result;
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
