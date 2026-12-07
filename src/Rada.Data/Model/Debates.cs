using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rada.Data.Model;

/// <summary>An agenda question on one day, built by the debates stage from aligned utterances; rebuilt per day.</summary>
public sealed class Debate
{
    public long QuestionId { get; set; }
    public DateOnly DebateDate { get; set; }
    public string? FamilyKey { get; set; }
    public string? Number { get; set; }

    /// <summary>R1 | R1W | R2 | CANCEL | REJECT | REPEAT | ADOPTION | OTHER.</summary>
    public required string Stage { get; set; }
}

/// <summary>A person's speech in a debate (on an amendment, when there is one).</summary>
public sealed class Speech
{
    /// <summary>question:yyyymmdd:person:amendment.</summary>
    public required string SpeechId { get; set; }

    public long QuestionId { get; set; }
    public DateOnly DebateDate { get; set; }
    public required string PersonId { get; set; }

    /// <summary>The position of the first paragraph in the day.</summary>
    public int Ord { get; set; }

    /// <summary>report | co_report | amendment | vote_motive | faction_statement | procedural | discussion.</summary>
    public required string SpeechType { get; set; }

    public int AmendmentNo { get; set; }
    public required string[] UtteranceIds { get; set; }
    public required string[] SegmentIds { get; set; }
    public int Words { get; set; }

    /// <summary>SHA-256 of the speech text: the key of the analysis cache.</summary>
    public required string TextHash { get; set; }
}

public sealed class DebateConfiguration : IEntityTypeConfiguration<Debate>
{
    public void Configure(EntityTypeBuilder<Debate> builder)
    {
        builder.ToTable("debates");
        builder.HasKey(e => new { e.QuestionId, e.DebateDate });
        builder.HasOne<AgendaQuestion>().WithMany().HasForeignKey(e => e.QuestionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => e.FamilyKey).HasDatabaseName("debates_family_idx");
    }
}

public sealed class SpeechConfiguration : IEntityTypeConfiguration<Speech>
{
    public void Configure(EntityTypeBuilder<Speech> builder)
    {
        builder.ToTable("speeches");
        builder.HasKey(e => e.SpeechId);
        builder.Property(e => e.AmendmentNo).HasDefaultValueSql("0");
        builder.HasOne<Debate>().WithMany().HasForeignKey(e => new { e.QuestionId, e.DebateDate }).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(e => new { e.QuestionId, e.DebateDate }).HasDatabaseName("speeches_debate_idx");
        builder.HasIndex(e => e.PersonId).HasDatabaseName("speeches_person_idx");
    }
}
