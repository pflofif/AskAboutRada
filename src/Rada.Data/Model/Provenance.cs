using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rada.Data.Model;

/// <summary>A version of a source the pipeline read.</summary>
public sealed class SourceSnapshot
{
    public long SnapshotId { get; set; }

    /// <summary>parlamint | rada.</summary>
    public required string Source { get; set; }

    public required string Version { get; set; }
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>jsonb.</summary>
    public required string Manifest { get; set; }
}

/// <summary>One run of a stage, with what it counted (<see cref="Stats"/>, jsonb).</summary>
public sealed class PipelineRun
{
    public long RunId { get; set; }
    public required string Stage { get; set; }
    public required string PipelineVersion { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>running | succeeded | failed.</summary>
    public string? Status { get; set; }

    public string? Stats { get; set; }
}

/// <summary>Incremental ingest: a source file whose SHA-256 has not changed is not read again.</summary>
public sealed class IngestedFile
{
    /// <summary>parlamint | rada.</summary>
    public required string Source { get; set; }

    /// <summary>Relative to the data directory, forward slashes.</summary>
    public required string Path { get; set; }

    public required string Sha256 { get; set; }
    public DateTimeOffset IngestedAt { get; set; }
}

public sealed class SourceSnapshotConfiguration : IEntityTypeConfiguration<SourceSnapshot>
{
    public void Configure(EntityTypeBuilder<SourceSnapshot> builder)
    {
        builder.ToTable("source_snapshots", t => t.HasCheckConstraint("source_snapshots_source_check", "source IN ('parlamint', 'rada')"));
        builder.HasKey(e => e.SnapshotId);
        builder.HasAlternateKey(e => new { e.Source, e.Version });
        builder.Property(e => e.SnapshotId).UseIdentityAlwaysColumn();
        builder.Property(e => e.Manifest).HasColumnType("jsonb");
    }
}

public sealed class PipelineRunConfiguration : IEntityTypeConfiguration<PipelineRun>
{
    public void Configure(EntityTypeBuilder<PipelineRun> builder)
    {
        builder.ToTable("pipeline_runs", t => t.HasCheckConstraint("pipeline_runs_status_check", "status IN ('running', 'succeeded', 'failed')"));
        builder.HasKey(e => e.RunId);
        builder.Property(e => e.RunId).UseIdentityAlwaysColumn();
        builder.Property(e => e.StartedAt).HasDefaultValueSql("now()");
        builder.Property(e => e.Status).IsRequired().HasDefaultValueSql("'running'");
        builder.Property(e => e.Stats).IsRequired().HasColumnType("jsonb").HasDefaultValueSql("'{}'");
    }
}

public sealed class IngestedFileConfiguration : IEntityTypeConfiguration<IngestedFile>
{
    public void Configure(EntityTypeBuilder<IngestedFile> builder)
    {
        builder.ToTable("ingested_files");
        builder.HasKey(e => new { e.Source, e.Path });
        builder.Property(e => e.IngestedAt).HasDefaultValueSql("now()");
    }
}
