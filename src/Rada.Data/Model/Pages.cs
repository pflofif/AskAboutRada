using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rada.Data.Model;

/// <summary>
/// How each faction voted, by faction at the time of the vote (<see cref="FactionMembership"/>), not by the faction
/// code of the roll-call results. Registrations are not votes and are left out.
/// </summary>
public sealed class VoteFactionTally
{
    public int VoteEventId { get; set; }

    /// <summary>Null: members no membership covers at the time.</summary>
    public short? FactionCode { get; set; }

    public int VotesFor { get; set; }
    public int VotesAgainst { get; set; }
    public int Abstain { get; set; }
    public int NotVoting { get; set; }
    public int Absent { get; set; }
}

/// <summary>
/// The page of a bill family, built by materialize. Pages are documents served as they are: <c>json</c> keeps the text
/// and its key order and is not re-serialised on every read, and nothing queries inside them.
/// </summary>
public sealed class BillPage
{
    public required string FamilyKey { get; set; }
    public required string Title { get; set; }

    /// <summary>Every member and debated number, for lookup by number.</summary>
    public required string[] Numbers { get; set; }

    /// <summary>The latest debate.</summary>
    public DateOnly LastDate { get; set; }

    public int Debates { get; set; }
    public int Speeches { get; set; }
    public required string PipelineVersion { get; set; }
    public DateTimeOffset BuiltAt { get; set; }
    public required string Payload { get; set; }
}

public sealed class DeputyPage
{
    /// <summary>The newest roll-call id of the person.</summary>
    public int RadaId { get; set; }

    /// <summary>Two after a change of surname.</summary>
    public required int[] RadaIds { get; set; }

    public string? PersonId { get; set; }
    public required string FullName { get; set; }

    /// <summary>Every name the person carried, for search.</summary>
    public required string Names { get; set; }

    public int Speeches { get; set; }
    public required string PipelineVersion { get; set; }
    public DateTimeOffset BuiltAt { get; set; }
    public required string Payload { get; set; }
}

/// <summary>
/// The analysis of a speech as the pages show it, written by materialize under the configuration the pages show. No
/// foreign key to speeches: the debates stage rebuilds them, and materialize rewrites this table.
/// </summary>
public sealed class SpeechAnalysisPage
{
    public required string SpeechId { get; set; }
    public required string Payload { get; set; }
}

public sealed class VoteFactionTallyConfiguration : IEntityTypeConfiguration<VoteFactionTally>
{
    public void Configure(EntityTypeBuilder<VoteFactionTally> builder)
    {
        builder.ToTable("vote_faction_tallies");
        builder.HasNoKey();
        builder.HasOne<VoteEvent>().WithMany().HasForeignKey(e => e.VoteEventId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<RadaFaction>().WithMany().HasForeignKey(e => e.FactionCode).OnDelete(DeleteBehavior.NoAction);

        // A unique constraint in the database (UNIQUE NULLS NOT DISTINCT) over the nullable faction_code: the model has
        // an index, and the baseline migration creates the constraint (ef-core plan §4).
        builder.HasIndex(e => new { e.VoteEventId, e.FactionCode })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasDatabaseName("vote_faction_tallies_vote_event_id_faction_code_key");
        builder.HasIndex(e => e.FactionCode).HasDatabaseName("vote_faction_tallies_faction_idx");
    }
}

public sealed class BillPageConfiguration : IEntityTypeConfiguration<BillPage>
{
    public void Configure(EntityTypeBuilder<BillPage> builder)
    {
        builder.ToTable("bill_pages");
        builder.HasKey(e => e.FamilyKey);
        builder.Property(e => e.Payload).HasColumnType("json");
        builder.HasIndex(e => e.Numbers).HasMethod("gin").HasDatabaseName("bill_pages_numbers_idx");
        builder.HasIndex(e => e.Title).HasMethod("gin").HasOperators("gin_trgm_ops").HasDatabaseName("bill_pages_title_trgm_idx");
    }
}

public sealed class DeputyPageConfiguration : IEntityTypeConfiguration<DeputyPage>
{
    public void Configure(EntityTypeBuilder<DeputyPage> builder)
    {
        builder.ToTable("deputy_pages");
        builder.HasKey(e => e.RadaId);
        builder.Property(e => e.RadaId).ValueGeneratedNever();
        builder.Property(e => e.Payload).HasColumnType("json");
        builder.HasOne<Deputy>().WithMany().HasForeignKey(e => e.RadaId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => e.RadaIds).HasMethod("gin").HasDatabaseName("deputy_pages_rada_ids_idx");
        builder.HasIndex(e => e.PersonId).HasDatabaseName("deputy_pages_person_idx");
        builder.HasIndex(e => e.Names).HasMethod("gin").HasOperators("gin_trgm_ops").HasDatabaseName("deputy_pages_names_trgm_idx");
    }
}

public sealed class SpeechAnalysisPageConfiguration : IEntityTypeConfiguration<SpeechAnalysisPage>
{
    public void Configure(EntityTypeBuilder<SpeechAnalysisPage> builder)
    {
        builder.ToTable("speech_analysis_pages");
        builder.HasKey(e => e.SpeechId);
        builder.Property(e => e.Payload).HasColumnType("json");
    }
}
