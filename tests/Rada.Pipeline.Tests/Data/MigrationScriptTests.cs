using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Rada.Data;

namespace Rada.Pipeline.Tests.Data;

/// <summary>
/// An applied migration is never edited (AGENTS.md): EF Core does not notice an edit, so every migration's SQL is kept as
/// it was released, in Data/Migrations/&lt;id&gt;.sql, and compared with what the migration generates now.
/// </summary>
public partial class MigrationScriptTests
{
    private static readonly string Released = Path.Combine(AppContext.BaseDirectory, "Data", "Migrations");

    [Fact]
    public void Every_migration_generates_the_sql_it_was_released_with()
    {
        using var context = Context();
        var migrator = context.GetService<IMigrator>();
        var previous = Migration.InitialDatabase;
        foreach (var id in context.Database.GetMigrations())
        {
            var path = Path.Combine(Released, id + ".sql");
            Assert.True(File.Exists(path),
                $"No released SQL for {id}. Write it once: dotnet ef migrations script {previous} {id} --project src/Rada.Data "
                + $"-o tests/Rada.Pipeline.Tests/Data/Migrations/{id}.sql");
            Assert.Equal(Normalize(File.ReadAllText(path)), Normalize(migrator.GenerateScript(previous, id)));
            previous = id;
        }
    }

    [Fact]
    public void Every_released_sql_belongs_to_a_migration()
    {
        using var context = Context();
        var migrations = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);

        Assert.All(Directory.GetFiles(Released, "*.sql"), path => Assert.Contains(Path.GetFileNameWithoutExtension(path), migrations));
    }

    private static RadaDbContext Context() =>
        new(new DbContextOptionsBuilder<RadaDbContext>().UseNpgsql("Host=localhost;Database=none").Options);

    /// <summary>Line endings, and the EF Core version recorded in the history, which a package update changes.</summary>
    private static string Normalize(string sql) =>
        ProductVersion().Replace(sql.Replace("\r\n", "\n", StringComparison.Ordinal).Trim(), "VALUES ('$1', '<version>');");

    [GeneratedRegex(@"VALUES \('([^']+)', '[^']+'\);")]
    private static partial Regex ProductVersion();
}
