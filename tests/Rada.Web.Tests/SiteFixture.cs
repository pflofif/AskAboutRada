extern alias api;
extern alias web;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ApiProgram = api::Program;
using RadaApiClient = web::Rada.Web.RadaApiClient;
using WebProgram = web::Program;

namespace Rada.Web.Tests;

/// <summary>
/// The whole site over the fixtures: a database built by every pipeline stage, the API on it, and the
/// web calling the API in memory. Requires Docker.
/// </summary>
public sealed class SiteFixture : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource? _database;

    public WebApplicationFactory<ApiProgram> Api { get; private set; } = null!;

    public WebApplicationFactory<WebProgram> Web { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        _database = await _postgres.CreateMigratedDatabaseAsync();
        await FixturePipeline.RunAsync(_database, _review, analyse: true);

        Api = new WebApplicationFactory<ApiProgram>()
            .WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:rada", _database.ConnectionString));
        Web = new WebApplicationFactory<WebProgram>().WithWebHostBuilder(host =>
        {
            host.UseSetting("Api:BaseUrl", "http://api.test/");
            host.ConfigureServices(services => services.AddHttpClient<RadaApiClient>().ConfigurePrimaryHttpMessageHandler(() => Api.Server.CreateHandler()));
        });
    }

    public async Task DisposeAsync()
    {
        await Web.DisposeAsync();
        await Api.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }

        await _postgres.DisposeAsync();
        _review.Delete(recursive: true);
    }
}
