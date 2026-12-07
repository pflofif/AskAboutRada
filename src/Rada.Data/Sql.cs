using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Rada.Data;

/// <summary>
/// Bulk loading over the context's connection: binary COPY and upserts through a staging table, which EF Core does not
/// have and which load millions of rows in seconds.
/// </summary>
internal static class Sql
{
    /// <summary>
    /// The context's connection, for binary COPY: commands on it run in the context's transaction. Open it first
    /// (<c>Database.BeginTransactionAsync</c> does).
    /// </summary>
    public static NpgsqlConnection Connection(this RadaDbContext db) => (NpgsqlConnection)db.Database.GetDbConnection();

    /// <summary>Binary COPY of <paramref name="rows"/>; value types are inferred from the CLR types.</summary>
    public static async Task<ulong> CopyAsync<T>(
        NpgsqlConnection connection,
        string table,
        IReadOnlyList<string> columns,
        IEnumerable<T> rows,
        Func<T, object?[]> values,
        CancellationToken cancellationToken)
    {
        await using var importer = await connection.BeginBinaryImportAsync(
            $"COPY {table} ({string.Join(", ", columns)}) FROM STDIN (FORMAT BINARY)", cancellationToken);
        foreach (var row in rows)
        {
            await importer.WriteRowAsync(cancellationToken, values(row));
        }

        return await importer.CompleteAsync(cancellationToken);
    }

    /// <summary>
    /// COPY into a temporary twin of <paramref name="table"/>, then insert, updating rows whose key
    /// already exists. Columns not listed are left untouched, so values computed by later stages survive.
    /// </summary>
    public static async Task UpsertAsync<T>(
        NpgsqlConnection connection,
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> keyColumns,
        IEnumerable<T> rows,
        Func<T, object?[]> values,
        CancellationToken cancellationToken)
    {
        var staging = $"staging_{table}";
        await ExecuteAsync(connection, $"CREATE TEMP TABLE {staging} (LIKE {table} INCLUDING DEFAULTS) ON COMMIT DROP", cancellationToken);
        await CopyAsync(connection, staging, columns, rows, values, cancellationToken);

        var columnList = string.Join(", ", columns);
        var updates = columns.Except(keyColumns).Select(c => $"{c} = EXCLUDED.{c}").ToList();
        var onConflict = updates.Count == 0 ? "DO NOTHING" : "DO UPDATE SET " + string.Join(", ", updates);
        await ExecuteAsync(connection, $"""
            INSERT INTO {table} ({columnList})
            SELECT {columnList} FROM {staging}
            ON CONFLICT ({string.Join(", ", keyColumns)}) {onConflict}
            """, cancellationToken);
        await ExecuteAsync(connection, $"DROP TABLE {staging}", cancellationToken);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
