using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Analysis;
using Rada.Data.Analysis;
using Rada.Data.Reports;
using Rada.Pipeline.Analysis;
using Rada.Pipeline.Reports;

namespace Rada.Pipeline.Tests.Reports;

/// <summary><c>export-review</c> on the speeches of 5599 in the fixtures, analysed by a stand-in for the model.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class AnalysisReviewStageTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private readonly DirectoryInfo _out = Directory.CreateTempSubdirectory("rada-eval-review-");
    private NpgsqlDataSource _database = null!;

    public async Task InitializeAsync()
    {
        _database = await postgres.CreateMigratedDatabaseAsync();
        await FixturePipeline.RunAsync(_database, _review);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _review.Delete(recursive: true);
        _out.Delete(recursive: true);
    }

    [Fact]
    public async Task One_row_per_analysed_speech_with_its_text_the_stance_and_the_checked_quotes()
    {
        // The first speech answers garbled twice: it has no stance, only invalid runs.
        var configuration = await AnalyseAsync(new EchoChatClient { Garble = n => n is 1 or 2 });

        var path = await ExportAsync(configuration);

        var (header, rows) = ReadCsv(path);
        Assert.Equal("5599-speech-analysis-v2-qwen3-8b-t0.csv", Path.GetFileName(path));
        Assert.Equal(AnalysisReviewStage.Header, header);
        Assert.Equal(await CountAsync("SELECT count(*) FROM stances") + 1, rows.Count);
        Assert.Single(rows, r => r["label"] == "invalid" && r["arg1_claim"].Length == 0);

        var analysed = rows.First(r => r["label"] == "pro");
        var text = await ScalarAsync("""
            SELECT string_agg(g.text, E'\n\n' ORDER BY u.i)
            FROM speeches s, unnest(s.segment_ids) WITH ORDINALITY u(segment_id, i) JOIN segments g USING (segment_id)
            WHERE s.speech_id = $1
            """, analysed["speech_id"]);
        Assert.Equal(text, analysed["text"]);
        Assert.Equal(("bill", "1/1", "Твердження.", "exact"), (analysed["target"], analysed["agreement"], analysed["arg1_claim"], analysed["arg1_check"]));
        Assert.Equal(await ScalarAsync("SELECT quote FROM arguments WHERE speech_id = $1", analysed["speech_id"]), analysed["arg1_quote"]);
        Assert.Equal("/speeches/" + analysed["speech_id"], analysed["site_path"]);
        Assert.StartsWith("https://", analysed["source_url"], StringComparison.Ordinal);
        Assert.All(rows, r => Assert.All(AnalysisReviewStage.VerdictColumns, c => Assert.Empty(r[c])));
    }

    [Fact]
    public async Task Blind_file_has_the_same_speeches_and_none_of_the_models_conclusion()
    {
        var configuration = await AnalyseAsync(new EchoChatClient());

        var full = await ExportAsync(configuration);
        var blind = await ExportAsync(configuration, blind: true);

        Assert.Equal("5599-speech-analysis-v2-qwen3-8b-t0-blind.csv", Path.GetFileName(blind));
        var (header, rows) = ReadCsv(blind);
        Assert.Equal(AnalysisReviewStage.BlindHeader, header);
        Assert.DoesNotContain(header, c => c is "label" or "target" or "agreement" or "rationale" or "site_path" || c.StartsWith("arg", StringComparison.Ordinal));
        var (_, fullRows) = ReadCsv(full);
        Assert.Equal(fullRows.Select(r => (r["speech_id"], r["text"])), rows.Select(r => (r["speech_id"], r["text"])));
        Assert.All(rows, r => Assert.All(AnalysisReviewStage.BlindVerdictColumns, c => Assert.Empty(r[c])));
    }

    [Fact]
    public async Task Existing_file_is_kept_as_it_may_hold_verdicts()
    {
        var configuration = await AnalyseAsync(new EchoChatClient());
        var path = Path.Combine(_out.FullName, "5599-speech-analysis-v2-qwen3-8b-t0.csv");
        const string Reviewed = "speech_id,correct_label\nx,pro\n";
        await File.WriteAllTextAsync(path, Reviewed);

        var written = await ExportAsync(configuration);

        Assert.Equal(path, written);
        Assert.Equal(Reviewed, await File.ReadAllTextAsync(path));
    }

    private async Task<AnalysisConfiguration> AnalyseAsync(EchoChatClient model)
    {
        var store = new AnalysisStore(_database.Contexts());
        var settings = new AnalysisSettings(0);
        await new AnalyzeStage(store, model, TimeProvider.System, NullLogger<AnalyzeStage>.Instance)
            .RunAsync(new AnalyzeRequest(["5599"], "qwen3:8b", settings, Runs: 1), CancellationToken.None);
        await new VerifyQuotesStage(store, NullLogger<VerifyQuotesStage>.Instance).RunAsync(CancellationToken.None);
        return AnalysisConfigurations.Ollama("qwen3:8b", settings, PromptCatalog.Current);
    }

    private Task<string> ExportAsync(AnalysisConfiguration configuration, bool blind = false) =>
        new AnalysisReviewStage(new AnalysisReviewStore(_database.Contexts()), NullLogger<AnalysisReviewStage>.Instance)
            .RunAsync(configuration, ["5599"], _out, CancellationToken.None, blind);

    /// <summary>RFC 4180 as <c>ReviewCsv</c> writes it: quoted fields may hold commas, quotes and line breaks.</summary>
    private static (List<string> Header, List<Dictionary<string, string>> Rows) ReadCsv(string path)
    {
        var text = File.ReadAllText(path);
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                record.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n')
            {
                record.Add(field.ToString());
                field.Clear();
                records.Add(record);
                record = [];
            }
            else if (c != '\r')
            {
                field.Append(c);
            }
        }

        var header = records[0];
        return (header, [.. records.Skip(1).Select(r => header.Zip(r).ToDictionary(f => f.First, f => f.Second, StringComparer.Ordinal))]);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> ScalarAsync(string sql, string parameter)
    {
        await using var command = _database.CreateCommand(sql);
        command.Parameters.AddWithValue(parameter);
        return (string?)await command.ExecuteScalarAsync();
    }
}
