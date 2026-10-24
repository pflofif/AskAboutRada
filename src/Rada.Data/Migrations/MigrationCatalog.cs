using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rada.Data.Migrations;

/// <summary>A SQL migration embedded in Rada.Data, named <c>NNNN_name.sql</c>.</summary>
public sealed record Migration(string Version, string Name, string Sql, string Checksum)
{
    /// <summary>
    /// SHA-256 of the script with line endings normalised to LF, so a checkout with
    /// <c>core.autocrlf</c> does not look like an edited migration.
    /// </summary>
    public static string ComputeChecksum(string sql)
    {
        var normalized = sql.Replace("\r\n", "\n", StringComparison.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}

public static partial class MigrationCatalog
{
    /// <summary>All embedded migrations, ordered by version.</summary>
    public static IReadOnlyList<Migration> Load() => Load(typeof(MigrationCatalog).Assembly);

    public static IReadOnlyList<Migration> Load(Assembly assembly)
    {
        var migrations = new List<Migration>();
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var match = ResourceName().Match(resource);
            if (!match.Success)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var sql = reader.ReadToEnd();
            migrations.Add(new Migration(match.Groups["version"].Value, match.Groups["name"].Value, sql, Migration.ComputeChecksum(sql)));
        }

        var duplicate = migrations.GroupBy(m => m.Version).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Two migrations share version {duplicate.Key}.");
        }

        return [.. migrations.OrderBy(m => m.Version, StringComparer.Ordinal)];
    }

    [GeneratedRegex(@"\.Migrations\.(?<version>\d{4})_(?<name>[a-z0-9_]+)\.sql$")]
    private static partial Regex ResourceName();
}
