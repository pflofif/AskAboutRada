extern alias api;

using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using ApiProgram = api::Program;

namespace Rada.Api.Tests;

/// <summary>The API over a database built from the fixtures by every pipeline stage. Requires Docker.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource? _database;

    public WebApplicationFactory<ApiProgram> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        _database = await _postgres.CreateMigratedDatabaseAsync();
        await FixturePipeline.RunAsync(_database, _review, analyse: true);
        Factory = new WebApplicationFactory<ApiProgram>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:rada", _database.ConnectionString));
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }

        await _postgres.DisposeAsync();
        _review.Delete(recursive: true);
    }
}
