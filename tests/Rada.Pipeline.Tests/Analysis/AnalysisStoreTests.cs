using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Core.Analysis;
using Rada.Data.Analysis;
using Rada.Data.Debates;
using Rada.Pipeline.Debates;

namespace Rada.Pipeline.Tests.Analysis;

/// <summary>The analysis tables on the fixtures: the queue of speeches, calls recorded once, verdicts replaced, debates rebuilt under them.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class AnalysisStoreTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly AnalysisConfiguration Sampled = new("ollama:qwen3:8b", "1.0.0", "prompt-v1", """{"temperature": 0.7}""", "settings-t07");
    private static readonly AnalysisConfiguration Greedy = Sampled with { Settings = """{"temperature": 0}""", SettingsHash = "settings-t0" };

    private static readonly SpeechAnalysisOutput Output = new(
        [new ArgumentOutput("Закон обмежить вплив олігархів на політику.", ArgumentPolarity.Pro, new QuoteOutput("p1", "шановні колеги"))],
        new StanceOutput("Закликає підтримати законопроєкт.", ["p1"], StanceTarget.Bill, StanceLabel.Pro));

    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private NpgsqlDataSource _database = null!;
    private AnalysisStore _store = null!;

    public async Task InitializeAsync()
    {
        _database = await postgres.CreateMigratedDatabaseAsync();
        await FixturePipeline.RunAsync(_database, _review);
        _store = new AnalysisStore(_database.Contexts());
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _review.Delete(recursive: true);
    }

    [Fact]
    public async Task Queue_of_5599_has_its_substantive_speeches_with_their_paragraphs_and_speaker_names()
    {
        var items = await QueueAsync(["5599"]);

        Assert.Equal(await ScalarAsync($"""
            SELECT count(*) FROM speeches s JOIN debates d USING (question_id, debate_date)
            WHERE d.family_key = '5599' AND s.speech_type <> 'procedural' AND s.words >= {AnalysisScope.MinWords}
            """), (long)items.Count);
        Assert.Contains(items, i => i.Subject is { Stage: "R1", SpeechType: "report" });
        Assert.Contains(items, i => i.Subject is { Stage: "R2", SpeechType: "amendment", AmendmentNo: > 0 });
        foreach (var item in items)
        {
            Assert.Equal("5599", item.Subject.FamilyKey);
            Assert.StartsWith("5599", item.Subject.Number);
            Assert.StartsWith("Проект ", item.Subject.Title);
            Assert.NotEmpty(item.SpeakerNames);
            Assert.Equal(await ScalarAsync($"SELECT segment_ids FROM speeches WHERE speech_id = '{item.SpeechId}'"), item.Paragraphs.Select(p => p.SegmentId));
            Assert.Equal(await ScalarAsync($"SELECT text FROM segments WHERE segment_id = '{item.Paragraphs[^1].SegmentId}'"), item.Paragraphs[^1].Text);
        }
    }

    [Fact]
    public async Task Queue_of_every_family_takes_in_5599()
    {
        var all = await QueueAsync(null);

        Assert.Superset((await QueueAsync(["5599"])).Select(i => i.SpeechId).ToHashSet(), all.Select(i => i.SpeechId).ToHashSet());
    }

    [Fact]
    public async Task Faction_names_for_masking_are_the_short_names_of_factions_and_groups()
    {
        var names = await _store.ReadFactionNamesAsync(CancellationToken.None);

        Assert.Contains("Слуга народу", names);
        Assert.Contains("Опозиційна платформа-за життя", names);
        Assert.DoesNotContain(names, n => n.Contains("Позафракційні", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Recording_a_call_again_replaces_its_row()
    {
        var item = (await QueueAsync(["5599"]))[0];
        var failed = await _store.WriteRunAsync(Sampled, Run(item, "input-a", 1, AnalysisRunStatus.Error), CancellationToken.None);

        var retried = await _store.WriteRunAsync(Sampled, Run(item, "input-a", 1, AnalysisRunStatus.Ok), CancellationToken.None);

        Assert.Equal(failed, retried);
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM analysis_runs"));
        Assert.Equal(("ok", (string?)null), await RowAsync<string, string?>($"SELECT status, error FROM analysis_runs WHERE run_id = {retried}"));
        var stored = Assert.Single(await _store.ReadRunsAsync(Sampled, CancellationToken.None));
        Assert.Equal((retried, "input-a", 1), (stored.RunId, stored.InputHash, stored.RunNo));
        Assert.Equal(Json(Output), Json(JsonSerializer.Deserialize(stored.Output, AnalysisJson.Compact.SpeechAnalysisOutput)!));
    }

    [Fact]
    public async Task Finished_calls_are_ok_or_invalid_and_belong_to_their_configuration()
    {
        var item = (await QueueAsync(["5599"]))[0];
        await _store.WriteRunAsync(Sampled, Run(item, "input-a", 1, AnalysisRunStatus.Ok), CancellationToken.None);
        await _store.WriteRunAsync(Sampled, Run(item, "input-a", 2, AnalysisRunStatus.Invalid), CancellationToken.None);
        await _store.WriteRunAsync(Sampled, Run(item, "input-a", 3, AnalysisRunStatus.Error), CancellationToken.None);
        await _store.WriteRunAsync(Greedy, Run(item, "input-b", 1, AnalysisRunStatus.Ok), CancellationToken.None);

        Assert.Equal([("input-a", 1), ("input-a", 2)], (await _store.ReadFinishedAsync(Sampled, CancellationToken.None)).Order());
        Assert.Equal([("input-b", 1)], await _store.ReadFinishedAsync(Greedy, CancellationToken.None));
        Assert.Single(await _store.ReadRunsAsync(Sampled, CancellationToken.None));
    }

    [Fact]
    public async Task Verifying_again_replaces_the_verdicts_of_its_configuration_only()
    {
        var item = (await QueueAsync(["5599"])).First(i => Words(i.Paragraphs[0].Text).Length >= 8);
        var sampled = await _store.WriteRunAsync(Sampled, Run(item, "input-a", 1, AnalysisRunStatus.Ok), CancellationToken.None);
        var greedy = await _store.WriteRunAsync(Greedy, Run(item, "input-a", 1, AnalysisRunStatus.Ok), CancellationToken.None);
        await _store.ReplaceVerdictsAsync(Greedy, [Stance(item, "input-a", greedy)], Arguments(item, greedy), CancellationToken.None);

        await _store.ReplaceVerdictsAsync(Sampled, [Stance(item, "input-a", sampled)], Arguments(item, sampled), CancellationToken.None);
        await _store.ReplaceVerdictsAsync(Sampled, [Stance(item, "input-a", sampled)], Arguments(item, sampled), CancellationToken.None);

        Assert.Equal(2L, await ScalarAsync("SELECT count(*) FROM stances"));
        Assert.Equal(4L, await ScalarAsync("SELECT count(*) FROM arguments"));
        Assert.Equal(("pro", "bill"), await RowAsync<string, string>($"SELECT label, target FROM stances WHERE run_id = {sampled}"));

        var (verification, segmentId) = await RowAsync<string, string>($"SELECT verification, segment_id FROM arguments WHERE run_id = {sampled} AND ord = 0");
        var (start, end) = await RowAsync<int, int>($"SELECT char_start, char_end FROM arguments WHERE run_id = {sampled} AND ord = 0");
        Assert.Equal(("exact", item.Paragraphs[0].SegmentId), (verification, segmentId));
        Assert.Equal(await ScalarAsync($"SELECT quote FROM arguments WHERE run_id = {sampled} AND ord = 0"), item.Paragraphs[0].Text[start..end]);
        Assert.Equal(("rejected", "not_found"), await RowAsync<string, string>($"SELECT verification, reason FROM arguments WHERE run_id = {sampled} AND ord = 1"));
    }

    [Fact]
    public async Task Each_kind_of_quote_check_fills_its_own_columns_and_leaves_the_rest_null()
    {
        var item = (await QueueAsync(["5599"]))[0];
        var runId = await _store.WriteRunAsync(Sampled, Run(item, "input-a", 1, AnalysisRunStatus.Ok), CancellationToken.None);
        var argument = Output.Arguments[0];
        var segmentId = item.Paragraphs[0].SegmentId;

        await _store.ReplaceVerdictsAsync(Sampled, [Stance(item, "input-a", runId)],
        [
            new ArgumentRow(runId, 0, item.SpeechId, argument, new ExactQuote(0, "шановні колеги", 0, 14, "relocated,trimmed"), segmentId),
            new ArgumentRow(runId, 1, item.SpeechId, argument, new SnappedQuote(0, "шановні колеги", 0, 14, 0.923), segmentId),
            new ArgumentRow(runId, 2, item.SpeechId, argument, new RejectedQuote("ellipsis"), null),
        ], CancellationToken.None);

        // concat() writes a null as an empty string: verification|quote|char_start|char_end|similarity|note|reason.
        Assert.Equal(
            ["exact|шановні колеги|0|14|1|relocated,trimmed|", "snapped|шановні колеги|0|14|0.923||", "rejected||||||ellipsis"],
            (string[])(await ScalarAsync($"""
                SELECT array_agg(concat(verification, '|', quote, '|', char_start, '|', char_end, '|', similarity, '|', note, '|', reason) ORDER BY ord)
                FROM arguments WHERE run_id = {runId}
                """))!);
    }

    [Fact]
    public async Task Rebuilding_debates_keeps_the_analyses_and_gives_the_speeches_the_same_input()
    {
        var factions = await _store.ReadFactionNamesAsync(CancellationToken.None);
        var before = await QueueAsync(["5599"]);
        var stances = new List<StanceRow>();
        foreach (var item in before)
        {
            var inputHash = InputHash(item, factions);
            stances.Add(Stance(item, inputHash, await _store.WriteRunAsync(Sampled, Run(item, inputHash, 1, AnalysisRunStatus.Ok), CancellationToken.None)));
        }

        await _store.ReplaceVerdictsAsync(Sampled, stances, [], CancellationToken.None);

        await new DebatesStage(new DebatesStore(_database.Contexts()), NullLogger<DebatesStage>.Instance).RunAsync(_review, CancellationToken.None);

        Assert.Equal((long)before.Count, await ScalarAsync("SELECT count(*) FROM analysis_runs"));
        Assert.Equal((long)before.Count, await ScalarAsync("SELECT count(*) FROM stances"));
        var after = await QueueAsync(["5599"]);
        var finished = await _store.ReadFinishedAsync(Sampled, CancellationToken.None);
        Assert.Equal(before.Select(i => i.SpeechId), after.Select(i => i.SpeechId));
        Assert.All(after, i => Assert.Contains((InputHash(i, factions), 1), finished));
    }

    private Task<IReadOnlyList<AnalysisItem>> QueueAsync(IReadOnlyCollection<string>? families) =>
        _store.ReadItemsAsync(families, AnalysisScope.SpeechTypes, AnalysisScope.MinWords, CancellationToken.None);

    private static AnalysisRun Run(AnalysisItem item, string inputHash, int runNo, AnalysisRunStatus status) => new(
        item.SpeechId, inputHash, item.TextHash, runNo, status, Attempts: status == AnalysisRunStatus.Ok ? 1 : 2,
        Output: status == AnalysisRunStatus.Ok ? Json(Output) : null,
        RawOutput: status == AnalysisRunStatus.Invalid ? """{"arguments": [""" : null,
        Error: status == AnalysisRunStatus.Error ? "The request timed out." : null,
        TokensIn: 2061, TokensOut: 549, LatencyMs: 37_400);

    private static StanceRow Stance(AnalysisItem item, string inputHash, long runId) =>
        new(item.SpeechId, inputHash, new StanceResult(StanceLabel.Pro, StanceTarget.Bill, 1, 1, 1), Output.Stance.Rationale, runId);

    /// <summary>A quote of the first six words of the first paragraph, and an invented one.</summary>
    private static IReadOnlyList<ArgumentRow> Arguments(AnalysisItem item, long runId)
    {
        var paragraphs = item.Paragraphs.Select(p => new SpeechParagraph(p.SegmentId, p.Text, new MaskedText(p.Text, []))).ToList();
        return
        [
            Row(0, new ArgumentOutput("Закон обмежить вплив олігархів.", ArgumentPolarity.Pro,
                new QuoteOutput("p1", string.Join(' ', Words(item.Paragraphs[0].Text).Take(6))))),
            Row(1, new ArgumentOutput("Твердження, якого не було.", ArgumentPolarity.Con,
                new QuoteOutput("p1", "цього в залі ніхто ніколи не казав"))),
        ];

        ArgumentRow Row(int ord, ArgumentOutput argument)
        {
            var check = QuoteVerifier.Verify(argument.Quote.Paragraph, argument.Quote.Text, paragraphs);
            return new ArgumentRow(runId, ord, item.SpeechId, argument, check, check is KeptQuote kept ? paragraphs[kept.Paragraph].SegmentId : null);
        }
    }

    /// <summary>A stand-in for the input hash of Rada.Analysis: the rendered message without the prompt.</summary>
    private static string InputHash(AnalysisItem item, IReadOnlyList<string> factions)
    {
        var mask = SpeakerMask.Create(item.SpeakerNames, factions);
        var message = AnalysisInput.Render(item.Subject, [.. item.Paragraphs.Select(p => mask.Mask(p.Text))]);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(message)));
    }

    private static string[] Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Json(SpeechAnalysisOutput output) => JsonSerializer.Serialize(output, AnalysisJson.Compact.SpeechAnalysisOutput);

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        return await command.ExecuteScalarAsync();
    }

    private async Task<(T1, T2)> RowAsync<T1, T2>(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.IsDBNull(0) ? default! : reader.GetFieldValue<T1>(0), reader.IsDBNull(1) ? default! : reader.GetFieldValue<T2>(1));
    }
}
