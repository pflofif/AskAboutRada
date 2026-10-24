using System.Globalization;
using Npgsql;

namespace Rada.Data.Reports;

/// <summary>Read-only queries for reports: rows come back as strings, ready for a table.</summary>
public sealed class ReportStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<IReadOnlyList<string>>> QueryAsync(string sql, CancellationToken cancellationToken, params object?[] parameters)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection, sql, parameters);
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
