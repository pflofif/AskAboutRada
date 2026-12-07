using Microsoft.EntityFrameworkCore;
using Rada.Data;

namespace Rada.Pipeline.Tests.Data;

/// <summary>The EF Core model against its migrations: a model change needs a migration (AGENTS.md, "Migrations are append-only").</summary>
public class ModelTests
{
    [Fact]
    public void The_model_has_no_change_the_migrations_lack()
    {
        using var context = new RadaDbContext(new DbContextOptionsBuilder<RadaDbContext>().UseNpgsql("Host=localhost;Database=none").Options);

        Assert.False(context.Database.HasPendingModelChanges());
    }
}
