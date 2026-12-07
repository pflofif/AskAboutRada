using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Rada.Data;

/// <summary>Small helpers over Npgsql: commands with positional parameters and binary COPY.</summary>
internal static class Sql
{
    /// <summary>
    /// The context's connection, for binary COPY: commands on it run in the context's transaction. Open it first
    /// (<c>Database.BeginTransactionAsync</c> does).
    /// </summary>
    public static NpgsqlConnection Connection(this RadaDbContext db) => (NpgsqlConnection)db.Database.GetDbConnection();

    // A lone string[] argument is spread into separate parameters (array covariance, and in C# 14 also
    // span conversions), so "= ANY($1)" would get one string: pass such an array as (object)array.
    public static Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken, params object?[] parameters) =>
        ExecuteAsync(Command(connection, sql, parameters), cancellationToken);

    public static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object?[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter ?? DBNull.Value });
        }

        return command;
    }

    private static async Task<int> ExecuteAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using (command)
        {
            return await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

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

    public static async Task<HashSet<T>> ReadSetAsync<T>(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        var set = new HashSet<T>();
        await using var command = Command(connection, sql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            set.Add(reader.GetFieldValue<T>(0));
        }

        return set;
    }
}
