using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Data.Alignment;
using Rada.Data.Debates;
using Rada.Data.Ingest;
using Rada.Data.Linking;
using Rada.Data.Provenance;
using Rada.Pipeline.Alignment;
using Rada.Pipeline.Debates;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;

namespace Rada.Pipeline.Tests.Ingest;

/// <summary>Both ingest stages on the fixtures, against a real database.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class IngestStagesTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource _database = null!;

    public async Task InitializeAsync()
    {
        _database = await postgres.CreateMigratedDatabaseAsync();
        await IngestAsync(force: false);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _review.Delete(recursive: true);
    }

    [Fact]
    public async Task Loads_both_sittings_of_both_days()
    {
        Assert.Equal(4L, await ScalarAsync("SELECT count(*) FROM sittings"));
        Assert.Equal(297L + 159 + 147 + 94, await ScalarAsync("SELECT count(*) FROM utterances"));
        Assert.Equal(997L + 520 + 532 + 325, await ScalarAsync("SELECT count(*) FROM segments"));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM segments WHERE text LIKE '%(Шум у залі)%'"));
        Assert.Equal("ДенисЛеонтійовичМалюська.1981",
            await ScalarAsync("SELECT person_id FROM utterances WHERE utterance_id = 'ParlaMint-UA_2021-07-01-m1.u102'"));
    }

    [Fact]
    public async Task Loads_registry_with_dated_names()
    {
        Assert.Equal(124L, await ScalarAsync("SELECT count(*) FROM persons"));
        Assert.True((long)(await ScalarAsync("SELECT count(*) FROM person_names"))! >= 124);
        Assert.Equal("parliamentaryGroup", await ScalarAsync("SELECT kind FROM orgs WHERE org_id = 'fr.sn'"));
    }

    [Fact]
    public async Task Loads_votes_with_roll_call_records()
    {
        Assert.Equal(275, await ScalarAsync("SELECT votes_for FROM vote_events WHERE vote_event_id = 14273"));
        Assert.True((long)(await ScalarAsync("SELECT count(*) FROM vote_records WHERE vote_event_id = 14273"))! > 400);
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM vote_records WHERE vote_event_id = 14272"));
        Assert.Equal(471L, await ScalarAsync("SELECT count(*) FROM deputies"));
        Assert.Equal("registration", await ScalarAsync("""
            SELECT DISTINCT v.kind FROM vote_events v JOIN chron_events c USING (vote_event_id) WHERE c.kind = 'registration'
            """));
    }

    [Fact]
    public async Task Speech_events_carry_the_name_key()
    {
        Assert.Equal("малюська|дл", await ScalarAsync("""
            SELECT short_key FROM chron_events WHERE name = 'Малюська Д. Л.' LIMIT 1
            """));
        Assert.Equal(2L, await ScalarAsync("SELECT count(DISTINCT event_date) FROM chron_events"));
    }

    [Fact]
    public async Task Agenda_and_bills_are_grouped_into_families()
    {
        Assert.Equal("5599", await ScalarAsync("SELECT family_key FROM agenda_questions WHERE question_id = 20210701183"));
        Assert.Equal("resolution", await ScalarAsync("SELECT role FROM bills WHERE number = '5599-П3'"));
        Assert.Equal("alternative", await ScalarAsync("SELECT role FROM bills WHERE number = '5599-1'"));
        Assert.True((long)(await ScalarAsync("SELECT count(*) FROM question_reporters WHERE question_id = 20210701186"))! >= 4);
    }

    [Fact]
    public async Task Faction_at_the_time_of_the_vote_comes_from_the_official_membership()
    {
        // 01.07.2021, "за основу" on 5599: Бойко was in OPZZh. The regenerated chronology file
        // carries the group he joined in 2022 ("Платформа за життя та мир", code 9).
        Assert.Equal((short)9, await ScalarAsync("SELECT faction_code FROM vote_records WHERE vote_event_id = 14273 AND rada_id = 325"));
        Assert.Equal((short)2, await ScalarAsync("""
            SELECT m.faction_code FROM vote_events v JOIN faction_memberships m ON m.rada_id = 325
            WHERE v.vote_event_id = 14273 AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            """));
        Assert.Equal(471L, await ScalarAsync("SELECT count(DISTINCT rada_id) FROM faction_memberships"));

        var issues = await File.ReadAllLinesAsync(Path.Combine(_review.FullName, "faction_membership_issues.csv"));
        Assert.Single(issues);
        var mismatches = await File.ReadAllLinesAsync(Path.Combine(_review.FullName, "faction_code_mismatches.csv"));
        Assert.Contains(mismatches, line => line.StartsWith("325,Бойко Юрій Анатолійович,9,2,2021-07-01,", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Links_speakers_to_roll_call_ids()
    {
        var stats = await new LinkPersonsStage(new LinkStore(_database.Contexts()), NullLogger<LinkPersonsStage>.Instance)
            .RunAsync(_review, CancellationToken.None);

        Assert.True((int)stats["conflicts"] == 0, await File.ReadAllTextAsync(Path.Combine(_review.FullName, "person_link_conflicts.csv")));
        Assert.True((int)stats["persons_linked"] > 50);
        Assert.Equal("Разумков Дмитро Олександрович", await ScalarAsync("""
            SELECT d.full_name FROM person_links l JOIN deputies d USING (rada_id)
            WHERE l.person_id = 'ДмитроОлександровичРазумков.1983'
            """));
        // Elected in 2019, the mandate ended the day he became Minister of Justice: a roll-call id exists.
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM person_links WHERE person_id = 'ДенисЛеонтійовичМалюська.1981'"));
        Assert.True(File.Exists(Path.Combine(_review.FullName, "unresolved_speakers.csv")));
    }

    [Fact]
    public async Task Aligns_utterances_to_questions_and_anchors_votes()
    {
        await new LinkPersonsStage(new LinkStore(_database.Contexts()), NullLogger<LinkPersonsStage>.Instance).RunAsync(_review, CancellationToken.None);
        var stats = await new AlignStage(new AlignStore(_database.Contexts()), NullLogger<AlignStage>.Instance).RunAsync(_review, CancellationToken.None);

        var regular = (int)stats["regular_direct"] + (int)stats.GetValueOrDefault("regular_fill", 0);
        Assert.True((int)stats["regular_direct"] >= 0.95 * regular, $"direct {stats["regular_direct"]} of {regular}");
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM utterances WHERE question_id IS NULL"));

        // The rapporteur on 5599 speaks within the 5599 family of questions (main bill and alternatives).
        Assert.Equal("5599", await ScalarAsync("""
            SELECT q.family_key FROM utterances u JOIN agenda_questions q USING (question_id)
            WHERE u.utterance_id = 'ParlaMint-UA_2021-07-01-m1.u102'
            """));

        // Amendment 934 (270 for) is read out in u76.p4, right before the final vote on 5599.
        Assert.Equal("ParlaMint-UA_2021-09-23-m0.u76.p4", await ScalarAsync("SELECT anchor_segment_id FROM vote_events WHERE vote_event_id = 15539"));
        Assert.NotNull(await ScalarAsync("SELECT anchor_segment_id FROM vote_events WHERE vote_event_id = 14273"));
    }

    [Fact]
    public async Task Builds_debates_of_both_readings_of_5599()
    {
        await new LinkPersonsStage(new LinkStore(_database.Contexts()), NullLogger<LinkPersonsStage>.Instance).RunAsync(_review, CancellationToken.None);
        await new AlignStage(new AlignStore(_database.Contexts()), NullLogger<AlignStage>.Instance).RunAsync(_review, CancellationToken.None);
        await new DebatesStage(new DebatesStore(_database.Contexts()), NullLogger<DebatesStage>.Instance).RunAsync(_review, CancellationToken.None);

        Assert.Equal("R1", await ScalarAsync("SELECT stage FROM debates WHERE question_id = 20210701183 AND debate_date = '2021-07-01'"));
        Assert.Equal("R2", await ScalarAsync("SELECT stage FROM debates WHERE question_id = 202109232 AND debate_date = '2021-09-23'"));

        Assert.Equal(("basis", (short)1), (await ScalarAsync("SELECT kind FROM vote_events WHERE vote_event_id = 14273"),
                                           await ScalarAsync("SELECT polarity FROM vote_events WHERE vote_event_id = 14273")));
        Assert.Equal("whole", await ScalarAsync("SELECT kind FROM vote_events WHERE vote_event_id = 15540"));
        Assert.Equal(934, await ScalarAsync("SELECT amendment_no FROM vote_events WHERE vote_event_id = 15539"));

        Assert.Equal("report", await ScalarAsync("""
            SELECT speech_type FROM speeches WHERE person_id = 'ДенисЛеонтійовичМалюська.1981' AND debate_date = '2021-07-01' ORDER BY ord LIMIT 1
            """));
        Assert.Equal("co_report", await ScalarAsync("""
            SELECT speech_type FROM speeches WHERE person_id = 'ОлександрМихайловичЗавітневич.1973' AND debate_date = '2021-07-01' LIMIT 1
            """));
        Assert.True((long)(await ScalarAsync("SELECT count(*) FROM speeches WHERE speech_type = 'amendment' AND debate_date = '2021-09-23'"))! > 0);
    }

    [Fact]
    public async Task Reporter_speeches_in_the_second_reading_of_5599_are_tied_to_the_amendments_presented()
    {
        await new LinkPersonsStage(new LinkStore(_database.Contexts()), NullLogger<LinkPersonsStage>.Instance).RunAsync(_review, CancellationToken.None);
        await new AlignStage(new AlignStore(_database.Contexts()), NullLogger<AlignStage>.Instance).RunAsync(_review, CancellationToken.None);
        var stats = await new DebatesStage(new DebatesStore(_database.Contexts()), NullLogger<DebatesStage>.Instance).RunAsync(_review, CancellationToken.None);

        // The committee reporter presents each decisive amendment right after the vote on the previous one,
        // before the chair names it: "Друга поправка … – це правка номер 38".
        var amendments = await ScalarAsync("""
            SELECT array_agg(amendment_no ORDER BY ord) FROM speeches
            WHERE person_id = 'ФедірВолодимировичВеніславський.1969' AND question_id = 202109232 AND debate_date = '2021-09-23' AND amendment_no <> 0
            """);

        Assert.Equal([10, 38, 43, 167, 271, 344, 406, 473, 598, 653, 794, 887, 934], (int[])amendments!);

        // Speeches tied to one amendment while naming only others are listed for review; the reporter's are not.
        var review = await File.ReadAllLinesAsync(Path.Combine(_review.FullName, "amendment_mentions.csv"));
        Assert.Equal((int)stats["amendment_speeches_naming_other_amendments"], review.Length - 1);
        Assert.DoesNotContain(review, line => line.Contains("Веніславський", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Second_run_skips_unchanged_files_and_changes_nothing()
    {
        var before = await CountsAsync();

        var (parlaMint, rada) = await IngestAsync(force: false);

        Assert.Equal(0, parlaMint["sittings_read"]);
        Assert.Equal(4, parlaMint["sittings_unchanged"]);
        Assert.Equal(0, rada["chronology_days_read"]);
        Assert.Equal(before, await CountsAsync());
    }

    [Fact]
    public async Task Forced_run_rereads_everything_without_duplicates()
    {
        var before = await CountsAsync();

        var (parlaMint, rada) = await IngestAsync(force: true);

        Assert.Equal(4, parlaMint["sittings_read"]);
        Assert.Equal(2, rada["chronology_days_read"]);
        Assert.Equal(before, await CountsAsync());
    }

    private async Task<(IReadOnlyDictionary<string, object> ParlaMint, IReadOnlyDictionary<string, object> Rada)> IngestAsync(bool force)
    {
        var files = new IngestedFiles(_database.Contexts());
        var provenance = new ProvenanceStore(_database.Contexts());
        var parlaMint = await new IngestParlaMintStage(new ParlaMintStore(_database.Contexts()), files, provenance, NullLogger<IngestParlaMintStage>.Instance)
            .RunAsync(Fixtures.Root, force, CancellationToken.None);
        var rada = await new IngestRadaStage(new OpenDataStore(_database.Contexts()), files, provenance, NullLogger<IngestRadaStage>.Instance)
            .RunAsync(Fixtures.Root, _review, force, CancellationToken.None);
        return (parlaMint, rada);
    }

    private async Task<string> CountsAsync()
    {
        var tables = new[] { "persons", "person_names", "affiliations", "orgs", "org_relations", "sittings", "utterances", "segments", "stage_notes",
                             "deputies", "faction_memberships", "agenda_questions", "question_reporters", "chron_events", "vote_events", "vote_records", "bills", "bill_passings" };
        var counts = new List<string>();
        foreach (var table in tables)
        {
            counts.Add($"{table}={await ScalarAsync($"SELECT count(*) FROM {table}")}");
        }

        return string.Join(' ', counts);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        return await command.ExecuteScalarAsync();
    }
}
