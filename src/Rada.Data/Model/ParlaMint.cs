using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace Rada.Data.Model;

/// <summary>A person of the ParlaMint registry, under the current name.</summary>
public sealed class Person
{
    /// <summary>ParlaMint xml:id, e.g. ДмитроОлександровичРазумков.1983.</summary>
    public required string PersonId { get; set; }

    public required string FullName { get; set; }
    public required string Surname { get; set; }
    public required string Forename { get; set; }
    public string? Patronymic { get; set; }

    /// <summary>Rada.Core.Names.ShortNameKey.</summary>
    public required string ShortKey { get; set; }

    public DateOnly? BirthDate { get; set; }
    public string? Sex { get; set; }
    public string[]? PhotoUrls { get; set; }

    /// <summary>Twenty birth dates in the registry are year-only.</summary>
    public short? BirthYear { get; set; }
}

/// <summary>Every dated spelling of a person's name: ten persons changed their name.</summary>
public sealed class PersonName
{
    public required string PersonId { get; set; }
    public short Ord { get; set; }
    public required string Surname { get; set; }
    public required string Forename { get; set; }
    public string? Patronymic { get; set; }
    public required string ShortKey { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public sealed class Org
{
    /// <summary>ParlaMint xml:id, e.g. fr.sn.</summary>
    public required string OrgId { get; set; }

    /// <summary>politicalParty | parliamentaryGroup | parliament | government | republic.</summary>
    public required string Kind { get; set; }

    public required string Name { get; set; }
    public string? Acronym { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public sealed class OrgRelation
{
    public long RelationId { get; set; }

    /// <summary>coalition | opposition | renaming | representing.</summary>
    public required string Relation { get; set; }

    public string[]? Mutual { get; set; }
    public string? Active { get; set; }
    public string? Passive { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? Term { get; set; }
}

public sealed class Affiliation
{
    public long AffiliationId { get; set; }
    public required string PersonId { get; set; }
    public required string OrgId { get; set; }

    /// <summary>member | representative | minister | head | ...</summary>
    public required string Role { get; set; }

    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }

    /// <summary>@ana, e.g. #ВРУ.9.</summary>
    public string? Term { get; set; }
}

public sealed class Sitting
{
    /// <summary>E.g. ParlaMint-UA_2021-07-01-m1.</summary>
    public required string SittingId { get; set; }

    public DateOnly SittingDate { get; set; }

    /// <summary>The -mN suffix.</summary>
    public short MeetingNo { get; set; }

    public short? Term { get; set; }
    public short? Session { get; set; }

    /// <summary>The official stenogram on rada.gov.ua.</summary>
    public string? SourceUrl { get; set; }

    public long? SnapshotId { get; set; }
}

public sealed class Utterance
{
    /// <summary>ParlaMint u/@xml:id.</summary>
    public required string UtteranceId { get; set; }

    public required string SittingId { get; set; }

    /// <summary>The position among the body elements of the sitting.</summary>
    public int Ord { get; set; }

    public string? PersonId { get; set; }

    /// <summary>chair | regular | guest.</summary>
    public required string Role { get; set; }

    public DateTime? StartedAt { get; set; }
    public bool TimeExact { get; set; }

    /// <summary>Set by align; cleared when the sitting is ingested again.</summary>
    public long? QuestionId { get; set; }

    /// <summary>direct | fill | none.</summary>
    public string? AlignMethod { get; set; }
}

/// <summary>A paragraph of an utterance.</summary>
public sealed class Segment
{
    /// <summary>ParlaMint seg/@xml:id.</summary>
    public required string SegmentId { get; set; }

    public required string UtteranceId { get; set; }
    public int Ord { get; set; }
    public required string Lang { get; set; }

    /// <summary>The exact source text, never rewritten.</summary>
    public required string Text { get; set; }

    /// <summary>Generated from <see cref="Text"/>.</summary>
    public NpgsqlTsVector? Tsv { get; set; }

    /// <summary>
    /// Per-paragraph time: a long chair utterance reads out several vote results, and each needs its own time to be
    /// paired with the right vote. Filled by ingest-parlamint.
    /// </summary>
    public DateTime? StartedAt { get; set; }
}

/// <summary>A stage direction: between utterances, or inside a paragraph it interrupts ("(Шум у залі)").</summary>
public sealed class StageNote
{
    public required string SittingId { get; set; }

    /// <summary>The same position counter as <see cref="Utterance.Ord"/>.</summary>
    public int Ord { get; set; }

    /// <summary>Set when the note sits inside an utterance.</summary>
    public string? UtteranceId { get; set; }

    /// <summary>narrative | comment | date | vocal | kinesic | incident.</summary>
    public required string Kind { get; set; }

    public required string Text { get; set; }

    /// <summary>The paragraph an inline direction was moved out of.</summary>
    public string? SegmentId { get; set; }
}

public sealed class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public void Configure(EntityTypeBuilder<Person> builder)
    {
        builder.ToTable("persons");
        builder.HasKey(e => e.PersonId);
        builder.Property(e => e.PhotoUrls).IsRequired().HasDefaultValueSql("'{}'::text[]");
        builder.HasIndex(e => e.ShortKey).HasDatabaseName("persons_short_key_idx");
    }
}

public sealed class PersonNameConfiguration : IEntityTypeConfiguration<PersonName>
{
    public void Configure(EntityTypeBuilder<PersonName> builder)
    {
        builder.ToTable("person_names");
        builder.HasKey(e => new { e.PersonId, e.Ord });
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => e.ShortKey).HasDatabaseName("person_names_short_key_idx");
    }
}

public sealed class OrgConfiguration : IEntityTypeConfiguration<Org>
{
    public void Configure(EntityTypeBuilder<Org> builder)
    {
        builder.ToTable("orgs");
        builder.HasKey(e => e.OrgId);
    }
}

public sealed class OrgRelationConfiguration : IEntityTypeConfiguration<OrgRelation>
{
    public void Configure(EntityTypeBuilder<OrgRelation> builder)
    {
        builder.ToTable("org_relations");
        builder.HasKey(e => e.RelationId);
        builder.Property(e => e.RelationId).UseIdentityAlwaysColumn();
        builder.Property(e => e.Mutual).IsRequired().HasDefaultValueSql("'{}'::text[]");
    }
}

public sealed class AffiliationConfiguration : IEntityTypeConfiguration<Affiliation>
{
    public void Configure(EntityTypeBuilder<Affiliation> builder)
    {
        builder.ToTable("affiliations");
        builder.HasKey(e => e.AffiliationId);
        builder.Property(e => e.AffiliationId).UseIdentityAlwaysColumn();
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Org>().WithMany().HasForeignKey(e => e.OrgId).OnDelete(DeleteBehavior.NoAction);

        // A unique constraint in the database (UNIQUE NULLS NOT DISTINCT): a key in EF Core cannot hold the nullable
        // from_date, so the model has an index and the baseline migration creates the constraint (ef-core plan §4).
        builder.HasIndex(e => new { e.PersonId, e.OrgId, e.Role, e.FromDate })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasDatabaseName("affiliations_person_id_org_id_role_from_date_key");
        builder.HasIndex(e => new { e.PersonId, e.FromDate }).HasDatabaseName("affiliations_person_idx");
    }
}

public sealed class SittingConfiguration : IEntityTypeConfiguration<Sitting>
{
    public void Configure(EntityTypeBuilder<Sitting> builder)
    {
        builder.ToTable("sittings");
        builder.HasKey(e => e.SittingId);
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(e => e.SnapshotId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => e.SittingDate).HasDatabaseName("sittings_date_idx");
    }
}

public sealed class UtteranceConfiguration : IEntityTypeConfiguration<Utterance>
{
    public void Configure(EntityTypeBuilder<Utterance> builder)
    {
        builder.ToTable("utterances", t =>
        {
            t.HasCheckConstraint("utterances_role_check", "role IN ('chair', 'regular', 'guest')");
            t.HasCheckConstraint("utterances_align_method_check", "align_method IN ('direct', 'fill', 'none')");
        });
        builder.HasKey(e => e.UtteranceId);
        builder.HasAlternateKey(e => new { e.SittingId, e.Ord });
        builder.Property(e => e.TimeExact).HasDefaultValueSql("false");
        builder.HasOne<Sitting>().WithMany().HasForeignKey(e => e.SittingId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AgendaQuestion>().WithMany().HasForeignKey(e => e.QuestionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => e.QuestionId).HasDatabaseName("utterances_question_idx");
        builder.HasIndex(e => e.PersonId).HasDatabaseName("utterances_person_idx");
    }
}

public sealed class SegmentConfiguration : IEntityTypeConfiguration<Segment>
{
    public void Configure(EntityTypeBuilder<Segment> builder)
    {
        // The column embedding vector(1024) (bge-m3) is not in the model: no code reads it yet, and the pgvector plugin
        // does not support this EF Core version. The baseline migration creates it.
        builder.ToTable("segments");
        builder.HasKey(e => e.SegmentId);
        builder.HasAlternateKey(e => new { e.UtteranceId, e.Ord });
        builder.Property(e => e.Tsv).HasColumnType("tsvector").HasComputedColumnSql("to_tsvector('simple', text)", stored: true);
        builder.HasOne<Utterance>().WithMany().HasForeignKey(e => e.UtteranceId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => e.Tsv).HasMethod("gin").HasDatabaseName("segments_tsv_idx");
    }
}

public sealed class StageNoteConfiguration : IEntityTypeConfiguration<StageNote>
{
    public void Configure(EntityTypeBuilder<StageNote> builder)
    {
        builder.ToTable("stage_notes");
        builder.HasKey(e => new { e.SittingId, e.Ord });
        builder.HasOne<Sitting>().WithMany().HasForeignKey(e => e.SittingId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Utterance>().WithMany().HasForeignKey(e => e.UtteranceId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Segment>().WithMany().HasForeignKey(e => e.SegmentId).OnDelete(DeleteBehavior.Cascade);

        // Replacing a sitting deletes its paragraphs and utterances; without these indexes each deleted row is checked
        // against the whole table: hours instead of a minute on the full corpus.
        builder.HasIndex(e => e.UtteranceId).HasDatabaseName("stage_notes_utterance_idx");
        builder.HasIndex(e => e.SegmentId).HasDatabaseName("stage_notes_segment_idx");
    }
}
