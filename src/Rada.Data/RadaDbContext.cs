using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Rada.Data.Model;

namespace Rada.Data;

/// <summary>
/// The database of AskAboutRada as EF Core sees it: the schema and its migrations, and the queries that need no tuning.
/// Bulk loading stays binary <c>COPY</c> on the context's connection, and queries tuned for a plan stay SQL
/// (docs/en/plans/ef-core.md §2). Entities are a persistence model; the domain types live in Rada.Core.
/// </summary>
public sealed class RadaDbContext(DbContextOptions<RadaDbContext> options) : DbContext(options)
{
    // Provenance
    public DbSet<SourceSnapshot> SourceSnapshots => Set<SourceSnapshot>();
    public DbSet<PipelineRun> PipelineRuns => Set<PipelineRun>();
    public DbSet<IngestedFile> IngestedFiles => Set<IngestedFile>();

    // ParlaMint
    public DbSet<Person> Persons => Set<Person>();
    public DbSet<PersonName> PersonNames => Set<PersonName>();
    public DbSet<Org> Orgs => Set<Org>();
    public DbSet<OrgRelation> OrgRelations => Set<OrgRelation>();
    public DbSet<Affiliation> Affiliations => Set<Affiliation>();
    public DbSet<Sitting> Sittings => Set<Sitting>();
    public DbSet<Utterance> Utterances => Set<Utterance>();
    public DbSet<Segment> Segments => Set<Segment>();
    public DbSet<StageNote> StageNotes => Set<StageNote>();

    // Rada open data
    public DbSet<Deputy> Deputies => Set<Deputy>();
    public DbSet<PersonLink> PersonLinks => Set<PersonLink>();
    public DbSet<RadaFaction> RadaFactions => Set<RadaFaction>();
    public DbSet<FactionMembership> FactionMemberships => Set<FactionMembership>();
    public DbSet<AgendaQuestion> AgendaQuestions => Set<AgendaQuestion>();
    public DbSet<QuestionReporter> QuestionReporters => Set<QuestionReporter>();
    public DbSet<ChronEvent> ChronEvents => Set<ChronEvent>();
    public DbSet<VoteEvent> VoteEvents => Set<VoteEvent>();
    public DbSet<VoteRecord> VoteRecords => Set<VoteRecord>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<BillPassing> BillPassings => Set<BillPassing>();

    // Built by stages
    public DbSet<Debate> Debates => Set<Debate>();
    public DbSet<Speech> Speeches => Set<Speech>();
    public DbSet<VoteFactionTally> VoteFactionTallies => Set<VoteFactionTally>();

    // Pages, served as they are
    public DbSet<BillPage> BillPages => Set<BillPage>();
    public DbSet<DeputyPage> DeputyPages => Set<DeputyPage>();
    public DbSet<SpeechAnalysisPage> SpeechAnalysisPages => Set<SpeechAnalysisPage>();

    // Speech analysis (M3)
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<Stance> Stances => Set<Stance>();
    public DbSet<Argument> Arguments => Set<Argument>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector").HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RadaDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Every index is declared, as in the SQL schema before EF Core: a foreign key gets one where a stage deletes
        // the rows it references (AGENTS.md, "Index every column that references another table").
        configurationBuilder.Conventions.Remove<ForeignKeyIndexConvention>();
        configurationBuilder.Conventions.Add(_ => new PostgresNamesConvention());

        // Both sources give Kyiv local time without an offset (AGENTS.md): timestamp, not timestamptz.
        configurationBuilder.Properties<DateTime>().HaveColumnType("timestamp without time zone");
    }
}
