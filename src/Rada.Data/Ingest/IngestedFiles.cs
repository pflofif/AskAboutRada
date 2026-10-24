using Npgsql;

namespace Rada.Data.Ingest;

/// <summary>A source file the ingest stages have read, identified by path and content hash.</summary>
public sealed record SourceFile(string Source, string Path, string Sha256);

/// <summary>Which source files are already in the database, so unchanged ones are skipped.</summary>
public sealed class IngestedFiles(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyDictionary<string, string>> GetAsync(string source, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, "SELECT path, sha256 FROM ingested_files WHERE source = $1", source);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            files[reader.GetString(0)] = reader.GetString(1);
        }

        return files;
    }

    /// <summary>Records files inside the transaction that wrote their content, so both commit or neither does.</summary>
    internal static async Task MarkAsync(NpgsqlConnection connection, IEnumerable<SourceFile> files, CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            await Sql.ExecuteAsync(connection, """
                INSERT INTO ingested_files (source, path, sha256) VALUES ($1, $2, $3)
                ON CONFLICT (source, path) DO UPDATE SET sha256 = EXCLUDED.sha256, ingested_at = now()
                """, cancellationToken, file.Source, file.Path, file.Sha256);
        }
    }
}
