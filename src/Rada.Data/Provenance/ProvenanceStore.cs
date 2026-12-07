using Microsoft.EntityFrameworkCore;
using Rada.Data.Model;

namespace Rada.Data.Provenance;

/// <summary>Source snapshots and pipeline runs: what data a build used and what each stage did.</summary>
public sealed class ProvenanceStore(IDbContextFactory<RadaDbContext> contexts)
{
    /// <summary>The id of the snapshot; a snapshot seen before keeps its first fetch time and manifest.</summary>
    public async Task<long> EnsureSnapshotAsync(string source, string version, DateTimeOffset fetchedAt, string manifestJson, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var known = await db.SourceSnapshots
            .Where(s => s.Source == source && s.Version == version)
            .Select(s => (long?)s.SnapshotId)
            .SingleOrDefaultAsync(cancellationToken);
        if (known is { } snapshotId)
        {
            return snapshotId;
        }

        var snapshot = new SourceSnapshot { Source = source, Version = version, FetchedAt = fetchedAt, Manifest = manifestJson };
        db.SourceSnapshots.Add(snapshot);
        await db.SaveChangesAsync(cancellationToken);
        return snapshot.SnapshotId;
    }

    /// <summary>Records a stage as running; the database sets its start time.</summary>
    public async Task<long> StartRunAsync(string stage, string pipelineVersion, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var run = new PipelineRun { Stage = stage, PipelineVersion = pipelineVersion };
        db.PipelineRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return run.RunId;
    }

    public async Task FinishRunAsync(long runId, bool succeeded, string statsJson, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var status = succeeded ? "succeeded" : "failed";
        await db.PipelineRuns
            .Where(r => r.RunId == runId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.FinishedAt, _ => DateTimeOffset.UtcNow)
                .SetProperty(r => r.Status, status)
                .SetProperty(r => r.Stats, statsJson), cancellationToken);
    }
}
