using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data.Migrations;
using Testcontainers.PostgreSql;

namespace Rada.Pipeline.Tests.Data;

/// <summary>Runs against the same pgvector image the AppHost uses. Requires Docker.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("pgvector/pgvector:pg18").Build();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();

    /// <summary>A fresh, empty database for one test.</summary>
    public async Task<NpgsqlDataSource> CreateDatabaseAsync()
    {
        var name = "test_" + Guid.NewGuid().ToString("N");
        await using (var admin = NpgsqlDataSource.Create(Container.GetConnectionString()))
        await using (var command = admin.CreateCommand($"CREATE DATABASE {name}"))
        {
            await command.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(Container.GetConnectionString()) { Database = name };
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }
}

[Trait("Category", "Integration")]
public sealed class MigratorTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Applies_every_migration_to_an_empty_database()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        var migrations = MigrationCatalog.Load();

        var applied = await Migrator(database).ApplyAsync(migrations, CancellationToken.None);

        Assert.Equal(migrations.Count, applied.Count);
        Assert.True(await ExistsAsync(database, "SELECT 1 FROM pg_extension WHERE extname = 'vector'"));
        foreach (var table in new[] { "persons", "utterances", "segments", "agenda_questions", "vote_events", "vote_records", "bills" })
        {
            Assert.True(await ExistsAsync(database, $"SELECT 1 FROM information_schema.tables WHERE table_name = '{table}'"), table);
        }
    }

    [Fact]
    public async Task Second_run_applies_nothing()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        var migrations = MigrationCatalog.Load();
        await Migrator(database).ApplyAsync(migrations, CancellationToken.None);

        var applied = await Migrator(database).ApplyAsync(migrations, CancellationToken.None);

        Assert.Empty(applied);
    }

    [Fact]
    public async Task Edited_migration_is_rejected()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await Migrator(database).ApplyAsync([Create("0001", "CREATE TABLE a (id int);")], CancellationToken.None);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Migrator(database).ApplyAsync([Create("0001", "CREATE TABLE a (id bigint);")], CancellationToken.None));

        Assert.Contains("0001", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Database_ahead_of_the_code_is_rejected()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        var first = Create("0001", "CREATE TABLE a (id int);");
        await Migrator(database).ApplyAsync([first, Create("0002", "CREATE TABLE b (id int);")], CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Migrator(database).ApplyAsync([first], CancellationToken.None));
    }

    [Fact]
    public async Task Failed_migration_leaves_no_trace()
    {
        await using var database = await postgres.CreateDatabaseAsync();

        await Assert.ThrowsAsync<PostgresException>(() =>
            Migrator(database).ApplyAsync([Create("0001", "CREATE TABLE a (id int); SELECT broken;")], CancellationToken.None));

        Assert.False(await ExistsAsync(database, "SELECT 1 FROM information_schema.tables WHERE table_name = 'a'"));
        Assert.False(await ExistsAsync(database, "SELECT 1 FROM schema_migrations"));
    }

    private static Migrator Migrator(NpgsqlDataSource database) => new(database, NullLogger<Migrator>.Instance);

    private static Migration Create(string version, string sql) => new(version, "test", sql, Migration.ComputeChecksum(sql));

    private static async Task<bool> ExistsAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        return await command.ExecuteScalarAsync() is not null;
    }
}
