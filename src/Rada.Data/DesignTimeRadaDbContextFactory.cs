using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Rada.Data;

/// <summary>
/// The context for <c>dotnet ef migrations add</c>, which builds the model and connects to nothing. Run it from the
/// repository root: <c>dotnet ef migrations add &lt;Name&gt; --project src/Rada.Data</c>.
/// </summary>
public sealed class DesignTimeRadaDbContextFactory : IDesignTimeDbContextFactory<RadaDbContext>
{
    public RadaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RadaDbContext>().UseNpgsql("Host=localhost;Database=rada").Options);
}
