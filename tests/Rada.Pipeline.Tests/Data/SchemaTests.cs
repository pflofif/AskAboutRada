using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data;
using Rada.Data.Migrations.Legacy;

namespace Rada.Pipeline.Tests.Data;

/// <summary>The EF Core model and its migrations against the schema the SQL migrations built (docs/en/plans/ef-core.md §5).</summary>
public class ModelTests
{
    [Fact]
    public void The_model_has_no_change_the_migrations_lack()
    {
        using var context = new RadaDbContext(new DbContextOptionsBuilder<RadaDbContext>().UseNpgsql("Host=localhost;Database=none").Options);

        Assert.False(context.Database.HasPendingModelChanges());
    }
}

[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class SchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Ef_migrations_build_the_schema_the_sql_migrations_built()
    {
        await using var legacy = await postgres.CreateDatabaseAsync();
        await new LegacyMigrator(legacy, NullLogger<LegacyMigrator>.Instance).ApplyAsync(LegacyMigrationCatalog.Load(), CancellationToken.None);
        await using var ef = await postgres.CreateDatabaseAsync();
        await using (var context = new RadaDbContext(new DbContextOptionsBuilder<RadaDbContext>().UseNpgsql(ef).Options))
        {
            await context.Database.MigrateAsync();
        }

        // Only the history of the migrations differs.
        await ExecuteAsync(legacy, "DROP TABLE schema_migrations");
        await ExecuteAsync(ef, """DROP TABLE "__EFMigrationsHistory" """);

        var expected = await postgres.DumpSchemaAsync(legacy);
        Assert.Contains("CREATE TABLE public.vote_records", expected, StringComparison.Ordinal);
        Assert.Equal(expected, await postgres.DumpSchemaAsync(ef));
    }

    private static async Task ExecuteAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
