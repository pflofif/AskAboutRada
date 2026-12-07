using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rada.Data.Model;

/// <summary>A roll-call id of the IX convocation: a deputy who changed surname has two.</summary>
public sealed class Deputy
{
    /// <summary>id_mp in the roll-call results.</summary>
    public int RadaId { get; set; }

    /// <summary>"id" in mps09-data.</summary>
    public int? PortalId { get; set; }

    public required string FullName { get; set; }
    public required string ShortKey { get; set; }
    public DateOnly? BirthDate { get; set; }

    /// <summary>Matches static.rada.gov.ua/dep_img9/&lt;photo_id&gt;.jpg.</summary>
    public string? PhotoId { get; set; }

    public short Convocation { get; set; }
    public DateOnly? DateBegin { get; set; }
    public DateOnly? DateEnd { get; set; }

    /// <summary>mps09-data "anketa_url": the deputy's page, as the register gives it.</summary>
    public string? ProfileUrl { get; set; }
}

/// <summary>A ParlaMint person linked to a roll-call id; a person who changed surname links to both ids.</summary>
public sealed class PersonLink
{
    public required string PersonId { get; set; }
    public int RadaId { get; set; }

    /// <summary>photo+name_birth | photo | name_birth | manual.</summary>
    public required string Method { get; set; }
}

public sealed class RadaFaction
{
    /// <summary>The faction code in the roll-call results; 0 = позафракційні.</summary>
    public short Code { get; set; }

    public required string Name { get; set; }

    /// <summary>faction | group | none.</summary>
    public required string Kind { get; set; }
}

/// <summary>
/// Official faction membership with exact times, from the deputies' transition statements (mps-trans_fr.csv). The
/// portal regenerated the chronology files in 2024–2026 with the membership of that moment, so
/// <see cref="VoteRecord.FactionCode"/> is not the faction at the time of the vote: before 2023-11 it differs from this
/// table for 13.5 % of deputy-days.
/// </summary>
public sealed class FactionMembership
{
    public int RadaId { get; set; }

    /// <summary>Kyiv local time, inclusive.</summary>
    public DateTime FromAt { get; set; }

    /// <summary>Exclusive; null while it lasts (also after the mandate ends).</summary>
    public DateTime? ToAt { get; set; }

    public short FactionCode { get; set; }
}

public sealed class AgendaQuestion
{
    /// <summary>id_question.</summary>
    public long QuestionId { get; set; }

    public DateOnly AgendaDate { get; set; }

    /// <summary>The registration number, e.g. 5599-П3; null for items that are not bills.</summary>
    public string? Number { get; set; }

    /// <summary>Д | П | У | Б.</summary>
    public string? InitKind { get; set; }

    public required string Title { get; set; }
    public string? FamilyKey { get; set; }
}

public sealed class QuestionReporter
{
    public long QuestionId { get; set; }
    public short Ord { get; set; }

    /// <summary>D (доповідач) | S (співдоповідач).</summary>
    public char Kind { get; set; }

    public string? Position { get; set; }
    public required string Name { get; set; }
    public int? RadaId { get; set; }
}

/// <summary>
/// An event of the agenda chronology. A question can be visited several times a day (a bill and its alternatives are
/// debated together), so events are numbered within the day, not within the question.
/// </summary>
public sealed class ChronEvent
{
    public DateOnly EventDate { get; set; }
    public int Ord { get; set; }

    /// <summary>Not a foreign key: 16 chronology questions are missing from the agenda dictionary.</summary>
    public long QuestionId { get; set; }

    public DateTime At { get; set; }

    /// <summary>speech | vote | registration | open_vote | other.</summary>
    public required string Kind { get; set; }

    public required string Name { get; set; }

    /// <summary>Speeches only: Rada.Core.Names.ShortNameKey.</summary>
    public string? ShortKey { get; set; }

    public int? VoteEventId { get; set; }
}

public sealed class VoteEvent
{
    /// <summary>id_event.</summary>
    public int VoteEventId { get; set; }

    public long QuestionId { get; set; }
    public DateTime At { get; set; }
    public required string Title { get; set; }

    /// <summary>basis | whole | amendment | cancel_resolution | registration | ... (the debates stage).</summary>
    public string? Kind { get; set; }

    /// <summary>−1, 0 or 1: whether "for" moves the bill forward, back, or neither.</summary>
    public short? Polarity { get; set; }

    public string? Stage { get; set; }
    public int? VotesFor { get; set; }
    public int? VotesAgainst { get; set; }
    public int? Abstain { get; set; }
    public int? NotVoting { get; set; }
    public int? Absent { get; set; }
    public int? Presence { get; set; }
    public int? Total { get; set; }
    public bool? Adopted { get; set; }

    /// <summary>The paragraph that announces the result; recomputed by align after a sitting is ingested again.</summary>
    public string? AnchorSegmentId { get; set; }

    public int? AmendmentNo { get; set; }

    /// <summary>The bill a "for" vote is about; for cancel resolutions, the family's main bill.</summary>
    public string? TargetNumber { get; set; }

    /// <summary>The Rada.Core.Votes.VoteSemantics rule that classified the vote.</summary>
    public string? RuleId { get; set; }
}

public sealed class VoteRecord
{
    public int VoteEventId { get; set; }
    public int RadaId { get; set; }

    /// <summary>As the portal gives it: not the faction at the time of the vote (see <see cref="FactionMembership"/>).</summary>
    public short FactionCode { get; set; }

    /// <summary>0 absent, 1 for, 2 against, 3 abstain, 4 not voting, 5 present.</summary>
    public short Choice { get; set; }
}

public sealed class Bill
{
    public int BillId { get; set; }
    public required string Number { get; set; }
    public required string FamilyKey { get; set; }

    /// <summary>main | alternative | revised | resolution.</summary>
    public string? Role { get; set; }

    public required string Type { get; set; }
    public required string Title { get; set; }
    public DateOnly? RegisteredAt { get; set; }
    public string? Initiator { get; set; }
    public string? Rubric { get; set; }
    public string? CurrentPhase { get; set; }
    public DateOnly? CurrentPhaseDate { get; set; }

    /// <summary>bills_main "url": the bill's card, as the register gives it.</summary>
    public string? SourceUrl { get; set; }
}

public sealed class BillPassing
{
    public int BillId { get; set; }
    public short Ord { get; set; }
    public DateOnly PassedOn { get; set; }
    public required string Title { get; set; }
}

public sealed class DeputyConfiguration : IEntityTypeConfiguration<Deputy>
{
    public void Configure(EntityTypeBuilder<Deputy> builder)
    {
        builder.ToTable("deputies");
        builder.HasKey(e => e.RadaId);
        builder.Property(e => e.RadaId).ValueGeneratedNever();
        builder.HasIndex(e => e.PhotoId).HasDatabaseName("deputies_photo_idx");
    }
}

public sealed class PersonLinkConfiguration : IEntityTypeConfiguration<PersonLink>
{
    public void Configure(EntityTypeBuilder<PersonLink> builder)
    {
        builder.ToTable("person_links", t =>
            t.HasCheckConstraint("person_links_method_check", "method IN ('photo+name_birth', 'photo', 'name_birth', 'manual')"));
        builder.HasKey(e => new { e.PersonId, e.RadaId });
        builder.HasAlternateKey(e => e.RadaId);
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Deputy>().WithMany().HasForeignKey(e => e.RadaId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class RadaFactionConfiguration : IEntityTypeConfiguration<RadaFaction>
{
    public void Configure(EntityTypeBuilder<RadaFaction> builder)
    {
        builder.ToTable("rada_factions", t => t.HasCheckConstraint("rada_factions_kind_check", "kind IN ('faction', 'group', 'none')"));
        builder.HasKey(e => e.Code);
        builder.Property(e => e.Code).ValueGeneratedNever();
    }
}

public sealed class FactionMembershipConfiguration : IEntityTypeConfiguration<FactionMembership>
{
    public void Configure(EntityTypeBuilder<FactionMembership> builder)
    {
        builder.ToTable("faction_memberships");
        builder.HasKey(e => new { e.RadaId, e.FromAt });
        builder.HasOne<Deputy>().WithMany().HasForeignKey(e => e.RadaId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<RadaFaction>().WithMany().HasForeignKey(e => e.FactionCode).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => e.FactionCode).HasDatabaseName("faction_memberships_faction_idx");
    }
}

public sealed class AgendaQuestionConfiguration : IEntityTypeConfiguration<AgendaQuestion>
{
    public void Configure(EntityTypeBuilder<AgendaQuestion> builder)
    {
        builder.ToTable("agenda_questions");
        builder.HasKey(e => e.QuestionId);
        builder.Property(e => e.QuestionId).ValueGeneratedNever();
        builder.HasIndex(e => e.FamilyKey).HasDatabaseName("agenda_questions_family_idx");
    }
}

public sealed class QuestionReporterConfiguration : IEntityTypeConfiguration<QuestionReporter>
{
    public void Configure(EntityTypeBuilder<QuestionReporter> builder)
    {
        builder.ToTable("question_reporters", t => t.HasCheckConstraint("question_reporters_kind_check", "kind IN ('D', 'S')"));
        builder.HasKey(e => new { e.QuestionId, e.Ord });
        builder.Property(e => e.Kind).HasColumnType("character(1)");
        builder.HasOne<AgendaQuestion>().WithMany().HasForeignKey(e => e.QuestionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Deputy>().WithMany().HasForeignKey(e => e.RadaId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ChronEventConfiguration : IEntityTypeConfiguration<ChronEvent>
{
    public void Configure(EntityTypeBuilder<ChronEvent> builder)
    {
        builder.ToTable("chron_events", t =>
            t.HasCheckConstraint("chron_events_kind_check", "kind IN ('speech', 'vote', 'registration', 'open_vote', 'other')"));
        builder.HasKey(e => new { e.EventDate, e.Ord });
        builder.HasIndex(e => e.QuestionId).HasDatabaseName("chron_events_question_idx");
        builder.HasIndex(e => e.VoteEventId).HasDatabaseName("chron_events_vote_idx");
    }
}

public sealed class VoteEventConfiguration : IEntityTypeConfiguration<VoteEvent>
{
    public void Configure(EntityTypeBuilder<VoteEvent> builder)
    {
        builder.ToTable("vote_events", t => t.HasCheckConstraint("vote_events_polarity_check", "polarity IN (-1, 0, 1)"));
        builder.HasKey(e => e.VoteEventId);
        builder.Property(e => e.VoteEventId).ValueGeneratedNever();
        builder.HasOne<Segment>().WithMany().HasForeignKey(e => e.AnchorSegmentId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(e => e.QuestionId).HasDatabaseName("vote_events_question_idx");
        builder.HasIndex(e => e.AnchorSegmentId).HasDatabaseName("vote_events_anchor_idx");
    }
}

public sealed class VoteRecordConfiguration : IEntityTypeConfiguration<VoteRecord>
{
    public void Configure(EntityTypeBuilder<VoteRecord> builder)
    {
        builder.ToTable("vote_records", t => t.HasCheckConstraint("vote_records_choice_check", "choice BETWEEN 0 AND 5"));
        builder.HasKey(e => new { e.VoteEventId, e.RadaId });
        builder.HasOne<VoteEvent>().WithMany().HasForeignKey(e => e.VoteEventId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Deputy>().WithMany().HasForeignKey(e => e.RadaId).OnDelete(DeleteBehavior.NoAction);

        // A deputy's votes for the API: one deputy's records are spread over the whole table, one per heap page. With
        // the choice in the index the query is an index-only scan (420 ms → 60 ms on full data). It serves the foreign
        // key on rada_id too.
        builder.HasIndex(e => new { e.RadaId, e.VoteEventId }).IncludeProperties(e => e.Choice).HasDatabaseName("vote_records_deputy_choice_idx");
    }
}

public sealed class BillConfiguration : IEntityTypeConfiguration<Bill>
{
    public void Configure(EntityTypeBuilder<Bill> builder)
    {
        builder.ToTable("bills", t => t.HasCheckConstraint("bills_role_check", "role IN ('main', 'alternative', 'revised', 'resolution')"));
        builder.HasKey(e => e.BillId);
        builder.Property(e => e.BillId).ValueGeneratedNever();
        builder.HasIndex(e => e.Number).HasDatabaseName("bills_number_idx");
        builder.HasIndex(e => e.FamilyKey).HasDatabaseName("bills_family_idx");
        builder.HasIndex(e => e.Title).HasMethod("gin").HasOperators("gin_trgm_ops").HasDatabaseName("bills_title_trgm_idx");
    }
}

public sealed class BillPassingConfiguration : IEntityTypeConfiguration<BillPassing>
{
    public void Configure(EntityTypeBuilder<BillPassing> builder)
    {
        builder.ToTable("bill_passings");
        builder.HasKey(e => new { e.BillId, e.Ord });
        builder.HasOne<Bill>().WithMany().HasForeignKey(e => e.BillId).OnDelete(DeleteBehavior.NoAction);
    }
}
