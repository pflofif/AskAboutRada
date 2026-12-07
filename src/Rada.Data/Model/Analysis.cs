using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rada.Data.Model;

// Speech analysis by a language model (M3, docs/en/plans/m3-speech-analysis.md §8–9). No foreign keys to speeches or
// segments: the debates stage rebuilds speeches day by day, and a cascade would delete analyses that took hours of GPU.
// A run belongs to its input (InputHash): a rebuilt speech that renders the same input gets the same runs back.

/// <summary>Every call of the model; failed calls are kept too.</summary>
public sealed class AnalysisRun
{
    public long RunId { get; set; }

    /// <summary>The speech the run was made for; a speech with the same input shares it.</summary>
    public required string SpeechId { get; set; }

    /// <summary>SHA-256 of the rendered input: prompt, subject, masked paragraphs, schema.</summary>
    public required string InputHash { get; set; }

    /// <summary><see cref="Speech.TextHash"/> at the time of the run.</summary>
    public required string TextHash { get; set; }

    /// <summary>provider:model, e.g. ollama:qwen3:8b.</summary>
    public required string Model { get; set; }

    /// <summary>jsonb: temperature, thinking, context size.</summary>
    public required string Settings { get; set; }

    public required string SettingsHash { get; set; }
    public required string PromptVersion { get; set; }
    public required string PromptHash { get; set; }
    public short RunNo { get; set; }

    /// <summary>ok | invalid | error.</summary>
    public required string Status { get; set; }

    /// <summary>2 after a repair.</summary>
    public short Attempts { get; set; }

    /// <summary>jsonb: the parsed output; null unless ok.</summary>
    public string? Output { get; set; }

    /// <summary>As returned, kept when it is invalid.</summary>
    public string? RawOutput { get; set; }

    public string? Error { get; set; }
    public int? TokensIn { get; set; }
    public int? TokensOut { get; set; }
    public int? LatencyMs { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One row per speech and configuration (model, prompt, settings), rebuilt by verify-quotes from the runs.</summary>
public sealed class Stance
{
    public required string SpeechId { get; set; }
    public required string Model { get; set; }
    public required string PromptHash { get; set; }
    public required string SettingsHash { get; set; }
    public required string InputHash { get; set; }

    /// <summary>pro | con | conditional | neutral | unclear.</summary>
    public required string Label { get; set; }

    /// <summary>bill | procedure | other_bill.</summary>
    public required string Target { get; set; }

    public short AgreementRuns { get; set; }
    public short TotalRuns { get; set; }

    /// <summary>Of the representative run.</summary>
    public required string Rationale { get; set; }

    /// <summary>The representative run.</summary>
    public long RunId { get; set; }
}

/// <summary>An argument of a successful run, with the quote checked against <see cref="Segment.Text"/>.</summary>
public sealed class Argument
{
    public long RunId { get; set; }
    public short Ord { get; set; }
    public required string SpeechId { get; set; }
    public required string Claim { get; set; }

    /// <summary>pro | con | neutral.</summary>
    public required string Polarity { get; set; }

    /// <summary>As the model cited it: p1, p2, …</summary>
    public required string Paragraph { get; set; }

    /// <summary>What the model wrote.</summary>
    public required string QuoteModel { get; set; }

    /// <summary>Where the quote was found; null when rejected.</summary>
    public string? SegmentId { get; set; }

    /// <summary>The verbatim span of the paragraph (exact or snapped).</summary>
    public string? Quote { get; set; }

    public int? CharStart { get; set; }
    public int? CharEnd { get; set; }

    /// <summary>exact | snapped | rejected.</summary>
    public required string Verification { get; set; }

    /// <summary>not_found | too_short | too_long | empty | ellipsis | no_paragraph.</summary>
    public string? Reason { get; set; }

    /// <summary>trimmed | relocated | relocated,trimmed.</summary>
    public string? Note { get; set; }

    public float? Similarity { get; set; }
}

public sealed class AnalysisRunConfiguration : IEntityTypeConfiguration<AnalysisRun>
{
    public void Configure(EntityTypeBuilder<AnalysisRun> builder)
    {
        builder.ToTable("analysis_runs", t => t.HasCheckConstraint("analysis_runs_status_check", "status IN ('ok', 'invalid', 'error')"));
        builder.HasKey(e => e.RunId);
        builder.HasAlternateKey(e => new { e.InputHash, e.Model, e.SettingsHash, e.RunNo });
        builder.Property(e => e.RunId).UseIdentityAlwaysColumn();
        builder.Property(e => e.Settings).HasColumnType("jsonb");
        builder.Property(e => e.Output).HasColumnType("jsonb");
        builder.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
        builder.HasIndex(e => e.SpeechId).HasDatabaseName("analysis_runs_speech_idx");
        builder.HasIndex(e => new { e.Model, e.PromptHash, e.SettingsHash }).HasDatabaseName("analysis_runs_configuration_idx");
    }
}

public sealed class StanceConfiguration : IEntityTypeConfiguration<Stance>
{
    public void Configure(EntityTypeBuilder<Stance> builder)
    {
        builder.ToTable("stances", t =>
        {
            t.HasCheckConstraint("stances_label_check", "label IN ('pro', 'con', 'conditional', 'neutral', 'unclear')");
            t.HasCheckConstraint("stances_target_check", "target IN ('bill', 'procedure', 'other_bill')");
        });
        builder.HasKey(e => new { e.SpeechId, e.Model, e.PromptHash, e.SettingsHash });
        builder.HasOne<AnalysisRun>().WithMany().HasForeignKey(e => e.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => e.RunId).HasDatabaseName("stances_run_idx");
    }
}

public sealed class ArgumentConfiguration : IEntityTypeConfiguration<Argument>
{
    public void Configure(EntityTypeBuilder<Argument> builder)
    {
        builder.ToTable("arguments", t =>
        {
            t.HasCheckConstraint("arguments_polarity_check", "polarity IN ('pro', 'con', 'neutral')");
            t.HasCheckConstraint("arguments_verification_check", "verification IN ('exact', 'snapped', 'rejected')");
        });
        builder.HasKey(e => new { e.RunId, e.Ord });
        builder.HasOne<AnalysisRun>().WithMany().HasForeignKey(e => e.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => e.SpeechId).HasDatabaseName("arguments_speech_idx");
        builder.HasIndex(e => e.SegmentId).HasDatabaseName("arguments_segment_idx");
    }
}
