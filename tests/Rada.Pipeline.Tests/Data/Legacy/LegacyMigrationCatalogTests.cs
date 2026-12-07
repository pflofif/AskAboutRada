using Rada.Data.Migrations.Legacy;

namespace Rada.Pipeline.Tests.Data.Legacy;

public class LegacyMigrationCatalogTests
{
    [Fact]
    public void Embedded_migrations_are_loaded_in_version_order()
    {
        var migrations = LegacyMigrationCatalog.Load();

        Assert.NotEmpty(migrations);
        Assert.Equal("0001", migrations[0].Version);
        Assert.Equal("initial", migrations[0].Name);
        Assert.Equal(migrations.Select(m => m.Version).Order(StringComparer.Ordinal), migrations.Select(m => m.Version));
    }

    [Fact]
    public void Checksum_ignores_line_ending_style()
    {
        Assert.Equal(
            LegacyMigration.ComputeChecksum("CREATE TABLE a (id int);\nCREATE TABLE b (id int);\n"),
            LegacyMigration.ComputeChecksum("CREATE TABLE a (id int);\r\nCREATE TABLE b (id int);\r\n"));
    }
}
