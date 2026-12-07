using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Rada.Data.Reports;

/// <summary>
/// Read-only queries for reports: rows come back as strings, ready for a table. A report's SQL has any number and type
/// of columns, so it runs as a command on the context's connection rather than as a typed EF Core query.
/// </summary>
public sealed class ReportStore(IDbContextFactory<RadaDbContext> contexts)
{
    /// <param name="parameters">Positional ($1, $2, …). A lone <c>string[]</c> argument is spread into separate
    /// parameters (array covariance), so "= ANY($1)" would get one string: pass such an array as <c>(object)array</c>.</param>
    public async Task<IReadOnlyList<IReadOnlyList<string>>> QueryAsync(string sql, CancellationToken cancellationToken, params object?[] parameters)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, db.Connection());
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter ?? DBNull.Value });
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<IReadOnlyList<string>>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "";
            }

            rows.Add(row);
        }

        return rows;
    }

    public async Task<string> ScalarAsync(string sql, CancellationToken cancellationToken, params object?[] parameters)
    {
        var rows = await QueryAsync(sql, cancellationToken, parameters);
        return rows.Count > 0 && rows[0].Count > 0 ? rows[0][0] : "";
    }
}
