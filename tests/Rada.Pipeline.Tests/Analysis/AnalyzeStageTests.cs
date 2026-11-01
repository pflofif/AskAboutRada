using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Analysis;
using Rada.Core.Pages;
using Rada.Data.Analysis;
using Rada.Pipeline.Analysis;

namespace Rada.Pipeline.Tests.Analysis;

/// <summary><c>analyze</c> and <c>verify-quotes</c> on the speeches of 5599 in the fixtures, with a stand-in for the model.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class AnalyzeStageTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource _database = null!;
    private AnalysisStore _store = null!;

    public async Task InitializeAsync()
    {
        _database = await postgres.CreateMigratedDatabaseAsync();
        await FixturePipeline.RunAsync(_database, _review);
        _store = new AnalysisStore(_database);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _review.Delete(recursive: true);
    }

    [Fact]
    public async Task Each_speech_gets_one_call_and_every_kept_quote_is_its_text()
    {
        var model = new EchoChatClient();

        var stats = await AnalyzeAsync(model, runs: 1);
        await VerifyAsync();

        var speeches = (int)stats["speeches"];
        Assert.True(speeches > 20);
        Assert.Equal((speeches, speeches), (model.Calls, (int)stats["ok"]));
        Assert.Equal((long)speeches, await ScalarAsync("SELECT count(*) FROM stances WHERE label = 'pro' AND agreement_runs = 1 AND total_runs = 1"));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM arguments WHERE verification = 'rejected' AND reason <> 'too_short'"));
        Assert.Equal(0L, await ScalarAsync("""
            SELECT count(*) FROM arguments a JOIN speeches s USING (speech_id) JOIN segments g ON g.segment_id = a.segment_id
            WHERE a.segment_id <> s.segment_ids[1] OR substr(g.text, a.char_start + 1, a.char_end - a.char_start) <> a.quote
            """));
    }

    [Fact]
    public async Task Second_run_makes_no_calls()
    {
        await AnalyzeAsync(new EchoChatClient(), runs: 1);
        var again = new EchoChatClient();

        var stats = await AnalyzeAsync(again, runs: 1);

        Assert.Equal((0, 0), (again.Calls, (int)stats["calls_planned"]));
    }

    [Fact]
    public async Task Three_runs_give_the_stance_of_the_majority()
    {
        var model = new EchoChatClient { ConSeeds = [44] };

        var stats = await AnalyzeAsync(model, runs: 3, temperature: 0.7);
        await VerifyAsync();

        var speeches = (int)stats["speeches"];
        Assert.Equal(3 * speeches, model.Calls);
        Assert.Equal((long)speeches, await ScalarAsync("SELECT count(*) FROM stances WHERE label = 'pro' AND agreement_runs = 2 AND total_runs = 3"));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM stances s JOIN analysis_runs r USING (run_id) WHERE r.run_no = 3"));
        Assert.Equal(3L * speeches, await ScalarAsync("SELECT count(*) FROM arguments"));
    }

    [Fact]
    public async Task Limit_stops_the_run_and_the_next_one_goes_on()
    {
        var stats = await AnalyzeAsync(new EchoChatClient(), runs: 1, maxCalls: 5);
        var rest = new EchoChatClient();

        await AnalyzeAsync(rest, runs: 1);

        Assert.Equal(("max_calls", 5), ((string)stats["stopped_by"], (int)stats["calls"]));
        Assert.Equal((int)stats["speeches"] - 5, rest.Calls);
    }

    [Fact]
    public async Task Failed_call_is_recorded_and_made_again_by_the_next_run()
    {
        await AnalyzeAsync(new EchoChatClient { Fail = n => n == 2 ? new HttpRequestException("Connection reset") : null }, runs: 1);
        Assert.Equal("Connection reset", await ScalarAsync("SELECT error FROM analysis_runs WHERE status = 'error'"));
        var retry = new EchoChatClient();

        await AnalyzeAsync(retry, runs: 1);

        Assert.Equal(1, retry.Calls);
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM analysis_runs WHERE status = 'error'"));
    }

    [Fact]
    public async Task Calls_failing_in_a_row_stop_the_run()
    {
        var model = new EchoChatClient { Fail = _ => new HttpRequestException("Connection refused") };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => AnalyzeAsync(model, runs: 1));

        Assert.Equal(AnalyzeStage.MaxConsecutiveErrors, model.Calls);
        Assert.Contains("Connection refused", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dry_run_only_counts()
    {
        var model = new EchoChatClient();

        var stats = await AnalyzeAsync(model, runs: 3, dryRun: true);

        Assert.Equal((0, 3 * (int)stats["speeches"]), (model.Calls, (int)stats["calls_planned"]));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM analysis_runs"));
    }

    [Fact]
    public async Task Verifying_again_gives_the_same_verdicts()
    {
        await AnalyzeAsync(new EchoChatClient { ConSeeds = [43] }, runs: 2, temperature: 0.7);
        await VerifyAsync();
        var before = await VerdictsAsync();

        await VerifyAsync();

        Assert.Equal(before, await VerdictsAsync());
    }

    [Fact]
    public async Task Pages_show_the_analyses_of_the_configuration_they_are_built_with()
    {
        var stats = await AnalyzeAsync(new EchoChatClient(), runs: 1);
        await VerifyAsync();
        var shown = AnalysisConfigurations.Ollama("qwen3:8b", new AnalysisSettings(0), PromptCatalog.SpeechAnalysisV1);

        var built = await FixturePipeline.Materialize(_database, shown).RunAsync(CancellationToken.None);

        Assert.Equal(stats["speeches"], built["speech_analyses"]);
        var page = JsonSerializer.Deserialize((string)(await ScalarAsync("SELECT payload::text FROM bill_pages WHERE family_key = '5599'"))!, PagesJson.Compact.BillPage)!;
        var analysed = page.Stages.SelectMany(s => s.Speeches).Where(s => s.Analysis is not null).ToList();
        Assert.Equal((int)stats["speeches"], analysed.Count);
        Assert.All(analysed, s =>
        {
            Assert.Equal(("ok", "pro", 1, 1, Sources.SpeechLlm), (s.Analysis!.Status, s.Analysis.Stance!.Label, s.Analysis.Stance.AgreementRuns, s.Analysis.Stance.TotalRuns, s.Analysis.Source));
            Assert.Equal([s.SegmentIds[0]], s.Analysis.Stance.EvidenceSegmentIds);
        });
        Assert.Equal((long)analysed.Count, await ScalarAsync("SELECT count(*) FROM speech_analysis_pages"));

        var other = await FixturePipeline.Materialize(_database, shown with { SettingsHash = new AnalysisSettings(0.7).Hash }).RunAsync(CancellationToken.None);

        Assert.Equal(0, other["speech_analyses"]);
    }

    private Task<IReadOnlyDictionary<string, object>> AnalyzeAsync(
        EchoChatClient model, int runs, double temperature = 0, int? maxCalls = null, bool dryRun = false) =>
        new AnalyzeStage(_store, model, TimeProvider.System, NullLogger<AnalyzeStage>.Instance)
            .RunAsync(new AnalyzeRequest(["5599"], "qwen3:8b", new AnalysisSettings(temperature), runs, maxCalls, DryRun: dryRun), CancellationToken.None);

    private Task<IReadOnlyDictionary<string, object>> VerifyAsync() =>
        new VerifyQuotesStage(_store, NullLogger<VerifyQuotesStage>.Instance).RunAsync(CancellationToken.None);

    private async Task<string?> VerdictsAsync() => (string?)await ScalarAsync("""
        SELECT (SELECT string_agg(concat_ws('|', speech_id, label, target, agreement_runs, total_runs, rationale, run_id), E'\n' ORDER BY speech_id) FROM stances)
            || (SELECT string_agg(concat_ws('|', run_id, ord, verification, segment_id, char_start, char_end, quote), E'\n' ORDER BY run_id, ord) FROM arguments)
        """);

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        return await command.ExecuteScalarAsync();
    }
}
