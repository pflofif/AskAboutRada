using Rada.Data.Migrations;

namespace Rada.Pipeline.Tests.Data;

public class MigrationCatalogTests
{
    [Fact]
    public void Embedded_migrations_are_loaded_in_version_order()
    {
        var migrations = MigrationCatalog.Load();

        Assert.NotEmpty(migrations);
        Assert.Equal("0001", migrations[0].Version);
        Assert.Equal("initial", migrations[0].Name);
        Assert.Equal(migrations.Select(m => m.Version).Order(StringComparer.Ordinal), migrations.Select(m => m.Version));
    }

    [Fact]
    public void Checksum_ignores_line_ending_style()
    {
        Assert.Equal(
            Migration.ComputeChecksum("CREATE TABLE a (id int);\nCREATE TABLE b (id int);\n"),
            Migration.ComputeChecksum("CREATE TABLE a (id int);\r\nCREATE TABLE b (id int);\r\n"));
    }
}
