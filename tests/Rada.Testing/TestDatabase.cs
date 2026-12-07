using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rada.Data;

namespace Rada.Testing;

public static class TestDatabase
{
    /// <summary>Contexts on a test database, for the stores: <c>new LinkStore(database.Contexts())</c>.</summary>
    public static IDbContextFactory<RadaDbContext> Contexts(this NpgsqlDataSource database) =>
        RadaDatabase.CreateContextFactory(database.ConnectionString);
}
