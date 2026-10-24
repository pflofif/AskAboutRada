using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data.Migrations;
using Testcontainers.PostgreSql;

namespace Rada.Pipeline.Tests;

/// <summary>One pgvector:pg18 container (the AppHost's image) shared by every integration test. Requires Docker.</summary>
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

    /// <summary>A fresh database with every migration applied.</summary>
    public async Task<NpgsqlDataSource> CreateMigratedDatabaseAsync()
    {
        var database = await CreateDatabaseAsync();
        await new Migrator(database, NullLogger<Migrator>.Instance).ApplyAsync(MigrationCatalog.Load(), CancellationToken.None);
        return database;
    }
}

[CollectionDefinition(Name)]
public sealed class SharedPostgres : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
