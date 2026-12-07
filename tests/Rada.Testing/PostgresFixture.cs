using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data;
using Rada.Data.Migrations;
using Rada.Data.Migrations.Legacy;
using Testcontainers.PostgreSql;
using Xunit;

namespace Rada.Testing;

/// <summary>One pgvector:pg18 container (the AppHost's image) shared by every integration test. Requires Docker.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("pgvector/pgvector:pg18").Build();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();

    /// <summary>
    /// A fresh, empty database for one test. Its <see cref="NpgsqlDataSource.ConnectionString"/>
    /// keeps the password, so a web host under test can connect with it.
    /// </summary>
    public async Task<NpgsqlDataSource> CreateDatabaseAsync()
    {
        var name = "test_" + Guid.NewGuid().ToString("N");
        await using (var admin = NpgsqlDataSource.Create(Container.GetConnectionString()))
        await using (var command = admin.CreateCommand($"CREATE DATABASE {name}"))
        {
            await command.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(Container.GetConnectionString()) { Database = name, PersistSecurityInfo = true };
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    /// <summary>A fresh database with every migration applied.</summary>
    public async Task<NpgsqlDataSource> CreateMigratedDatabaseAsync()
    {
        var database = await CreateDatabaseAsync();
        await new DatabaseMigrator(RadaDatabase.CreateContextFactory(database), NullLogger<DatabaseMigrator>.Instance).ApplyAsync(CancellationToken.None);
        return database;
    }

    /// <summary>A fresh database built by the SQL migrations that came before EF Core.</summary>
    public async Task<NpgsqlDataSource> CreateLegacyDatabaseAsync()
    {
        var database = await CreateDatabaseAsync();
        await new LegacyMigrator(database, NullLogger<LegacyMigrator>.Instance).ApplyAsync(LegacyMigrationCatalog.Load(), CancellationToken.None);
        return database;
    }

    /// <summary>
    /// <c>pg_dump --schema-only</c> of a database in the container, without the lines pg_dump 18 adds with a random
    /// token (<c>\restrict</c>, <c>\unrestrict</c>), so two dumps of the same schema are equal.
    /// </summary>
    public async Task<string> DumpSchemaAsync(NpgsqlDataSource database)
    {
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString);
        var uri = $"postgresql://{connection.Username}:{connection.Password}@localhost/{connection.Database}";
        var result = await Container.ExecAsync(["pg_dump", "--schema-only", "--no-owner", "--dbname", uri]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"pg_dump failed: {result.Stderr}");
        }

        return string.Join('\n', result.Stdout.Split('\n').Where(line => !line.StartsWith('\\')));
    }
}
