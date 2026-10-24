using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Core.Pages;
using Rada.Data.Alignment;
using Rada.Data.Debates;
using Rada.Data.Ingest;
using Rada.Data.Linking;
using Rada.Data.Pages;
using Rada.Data.Provenance;
using Rada.Pipeline.Alignment;
using Rada.Pipeline.Debates;
using Rada.Pipeline.Ingest;
using Rada.Pipeline.Linking;
using Rada.Pipeline.Pages;

namespace Rada.Pipeline.Tests.Pages;

/// <summary>Every stage on the fixtures, then <c>materialize</c>: the pages of 5599 and of its speakers.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class MaterializeStageTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource _database = null!;
    private IReadOnlyDictionary<string, object> _stats = null!;

    public async Task InitializeAsync()
    {
        _database = await postgres.CreateMigratedDatabaseAsync();
        var files = new IngestedFiles(_database);
        var provenance = new ProvenanceStore(_database);
        await new IngestParlaMintStage(new ParlaMintStore(_database), files, provenance, NullLogger<IngestParlaMintStage>.Instance)
            .RunAsync(Fixtures.Root, force: false, CancellationToken.None);
        await new IngestRadaStage(new OpenDataStore(_database), files, provenance, NullLogger<IngestRadaStage>.Instance)
            .RunAsync(Fixtures.Root, _review, force: false, CancellationToken.None);
        await new LinkPersonsStage(new LinkStore(_database), NullLogger<LinkPersonsStage>.Instance).RunAsync(_review, CancellationToken.None);
        await new AlignStage(new AlignStore(_database), NullLogger<AlignStage>.Instance).RunAsync(_review, CancellationToken.None);
        await new DebatesStage(new DebatesStore(_database), NullLogger<DebatesStage>.Instance).RunAsync(_review, CancellationToken.None);
        _stats = await Stage().RunAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _review.Delete(recursive: true);
    }

    [Fact]
    public async Task Faction_tallies_use_the_faction_at_the_time_of_the_vote()
    {
        // 01.07.2021, "за основу": OPZZh (2) existed; the groups formed in 2022 (9, 10) did not.
        var factions = await ListAsync<short>("SELECT faction_code FROM vote_faction_tallies WHERE vote_event_id = 14273");

        Assert.Contains((short)2, factions);
        Assert.DoesNotContain((short)9, factions);
        Assert.DoesNotContain((short)10, factions);
        Assert.Equal(0L, _stats["records_without_membership"]);
    }

    [Fact]
    public async Task Bill_page_of_5599_follows_both_readings()
    {
        var page = await BillPageAsync("5599");

        Assert.Equal("5599", page.Family.MainNumber);
        Assert.Contains(page.Family.Members, m => m is { Number: "5599-1", Role: "alternative" });
        var first = page.Stages.Single(s => s is { Stage: "R1", Date.Month: 7 });
        Assert.Equal([14271, 14272, 14273, 14274], first.Votes.Select(v => v.VoteEventId));
        Assert.Equal(8, first.Speeches.Count);
        Assert.Equal("https://www.rada.gov.ua/meeting/stenogr/show/7770.html", Assert.Single(first.Sittings).SourceUrl);

        var basis = first.Votes.Single(v => v.VoteEventId == 14273);
        Assert.Equal((275, 39, true), (basis.For, basis.Against, basis.Adopted));
        Assert.Equal(basis.Against, basis.ByFaction.Sum(f => f.Against));
        Assert.Contains(page.Factions, f => f is { Code: 2, ShortName: "Опозиційна платформа-за життя" });

        Assert.Contains(page.Stages, s => s is { Stage: "R2", Date.Month: 9 } && s.Votes.Any(v => v.Kind == "whole"));
    }

    [Fact]
    public async Task Speakers_carry_their_faction_on_the_day_and_their_own_votes()
    {
        var page = await BillPageAsync("5599");
        var speeches = page.Stages.SelectMany(s => s.Speeches).ToList();

        // The minister had a roll-call id, but his mandate ended in 2019: no faction in 2021.
        var minister = speeches.First(s => s.Speaker.PersonId == "ДенисЛеонтійовичМалюська.1981");
        Assert.Equal(("report", null), (minister.SpeechType, minister.Speaker.FactionCode));

        var coReport = speeches.Single(s => s.Speaker.PersonId == "ОлександрМихайловичЗавітневич.1973");
        Assert.Equal(("co_report", 1), (coReport.SpeechType, coReport.Speaker.FactionCode));
        Assert.Equal([new OwnVote(14273, "for", Sources.Vote)], coReport.OwnVotes);

        // A speech on amendment 10 shows the vote on that amendment and the final vote.
        var amendment = speeches.Single(s => s.AmendmentNo == 10);
        Assert.Equal([15527, 15540], amendment.OwnVotes.Select(v => v.VoteEventId));
    }

    [Fact]
    public async Task Any_number_of_the_family_finds_its_page()
    {
        Assert.Equal(["5599"], await ListAsync<string>("SELECT family_key FROM bill_pages WHERE numbers @> ARRAY['5599-П3']"));

        var page = await Stage().BuildBillAsync("5599-1", CancellationToken.None);

        Assert.Equal("5599", page.Family.Key);
    }

    [Fact]
    public async Task Deputy_who_changed_surname_has_one_page_under_the_newest_id()
    {
        var ids = Assert.Single(await ListAsync<int[]>("SELECT rada_ids FROM deputy_pages WHERE 134 = ANY(rada_ids)"));
        Assert.Equal([450, 134], ids);
        Assert.Equal(465L, await ScalarAsync("SELECT count(*) FROM deputy_pages"));

        var page = await DeputyPageAsync(450);

        Assert.Equal(["Рябуха Тетяна Василівна"], page.OtherNames);
        Assert.Contains(page.FactionHistory, f => f.FactionCode == 0 && f.From.Year == 2021);
    }

    [Fact]
    public async Task Deputy_page_compares_votes_with_the_faction_majority()
    {
        var page = await DeputyPageAsync(238);

        Assert.Equal(new Ratio(0, 2), page.Votes.FactionMajority.KeyVotes);
        var bill = Assert.Single(page.Bills);
        Assert.Equal("5599", bill.FamilyKey);
        Assert.Equal(14273, Assert.Single(Assert.Single(bill.Speeches).OwnVotes).VoteEventId);
    }

    [Fact]
    public async Task Rerun_replaces_the_pages_without_duplicates()
    {
        var before = (await ScalarAsync("SELECT count(*) FROM bill_pages"), await ScalarAsync("SELECT count(*) FROM deputy_pages"),
                      await ScalarAsync("SELECT count(*) FROM vote_faction_tallies"));

        await Stage().RunAsync(CancellationToken.None);

        Assert.Equal(before, (await ScalarAsync("SELECT count(*) FROM bill_pages"), await ScalarAsync("SELECT count(*) FROM deputy_pages"),
                              await ScalarAsync("SELECT count(*) FROM vote_faction_tallies")));
    }

    private MaterializeStage Stage() => new(new MaterializeStore(_database), TimeProvider.System, NullLogger<MaterializeStage>.Instance);

    private async Task<BillPage> BillPageAsync(string family) =>
        JsonSerializer.Deserialize((string)(await ScalarAsync($"SELECT payload::text FROM bill_pages WHERE family_key = '{family}'"))!, PagesJson.Compact.BillPage)!;

    private async Task<DeputyPage> DeputyPageAsync(int radaId) =>
        JsonSerializer.Deserialize((string)(await ScalarAsync($"SELECT payload::text FROM deputy_pages WHERE rada_id = {radaId}"))!, PagesJson.Compact.DeputyPage)!;

    private async Task<List<T>> ListAsync<T>(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<T>();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetFieldValue<T>(0));
        }

        return values;
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        return await command.ExecuteScalarAsync();
    }
}
