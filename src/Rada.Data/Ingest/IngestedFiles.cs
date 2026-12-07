using Microsoft.EntityFrameworkCore;

namespace Rada.Data.Ingest;

/// <summary>A source file the ingest stages have read, identified by path and content hash.</summary>
public sealed record SourceFile(string Source, string Path, string Sha256);

/// <summary>Which source files are already in the database, so unchanged ones are skipped.</summary>
public sealed class IngestedFiles(IDbContextFactory<RadaDbContext> contexts)
{
    public async Task<IReadOnlyDictionary<string, string>> GetAsync(string source, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.IngestedFiles
            .Where(f => f.Source == source)
            .ToDictionaryAsync(f => f.Path, f => f.Sha256, StringComparer.Ordinal, cancellationToken);
    }

    /// <summary>Records files inside the transaction that wrote their content, so both commit or neither does.</summary>
    internal static async Task MarkAsync(RadaDbContext db, IEnumerable<SourceFile> files, CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO ingested_files (source, path, sha256) VALUES ({file.Source}, {file.Path}, {file.Sha256})
                ON CONFLICT (source, path) DO UPDATE SET sha256 = EXCLUDED.sha256, ingested_at = now()
                """, cancellationToken);
        }
    }
}
