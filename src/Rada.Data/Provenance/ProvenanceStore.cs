using Npgsql;
using NpgsqlTypes;

namespace Rada.Data.Provenance;

/// <summary>Source snapshots and pipeline runs: what data a build used and what each stage did.</summary>
public sealed class ProvenanceStore(NpgsqlDataSource dataSource)
{
    public async Task<long> EnsureSnapshotAsync(string source, string version, DateTimeOffset fetchedAt, string manifestJson, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO source_snapshots (source, version, fetched_at, manifest) VALUES ($1, $2, $3, $4)
            ON CONFLICT (source, version) DO UPDATE SET fetched_at = source_snapshots.fetched_at
            RETURNING snapshot_id
            """, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = source });
        command.Parameters.Add(new NpgsqlParameter { Value = version });
        command.Parameters.Add(new NpgsqlParameter { Value = fetchedAt });
        command.Parameters.Add(new NpgsqlParameter { Value = manifestJson, NpgsqlDbType = NpgsqlDbType.Jsonb });
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<long> StartRunAsync(string stage, string pipelineVersion, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = Sql.Command(connection,
            "INSERT INTO pipeline_runs (stage, pipeline_version) VALUES ($1, $2) RETURNING run_id", stage, pipelineVersion);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task FinishRunAsync(long runId, bool succeeded, string statsJson, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE pipeline_runs SET finished_at = now(), status = $2, stats = $3 WHERE run_id = $1", connection);
        command.Parameters.Add(new NpgsqlParameter { Value = runId });
        command.Parameters.Add(new NpgsqlParameter { Value = succeeded ? "succeeded" : "failed" });
        command.Parameters.Add(new NpgsqlParameter { Value = statsJson, NpgsqlDbType = NpgsqlDbType.Jsonb });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
