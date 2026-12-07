using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Rada.Analysis;
using Rada.Data.Analysis;
using Rada.Data.Reports;
using Rada.Pipeline.Analysis;
using Rada.Pipeline.Reports;

namespace Rada.Pipeline.Tests.Reports;

/// <summary><c>analysis-report</c> on the speeches of 5599 in the fixtures, analysed by a stand-in for the model.</summary>
[Collection(SharedPostgres.Name)]
[Trait("Category", "Integration")]
public sealed class AnalysisReportStageTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DirectoryInfo _review = Directory.CreateTempSubdirectory("rada-review-");
    private readonly DirectoryInfo _reports = Directory.CreateTempSubdirectory("rada-reports-");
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
        _reports.Delete(recursive: true);
    }

    [Fact]
    public async Task Report_counts_every_call_and_quote_and_is_named_after_the_day_the_commit_and_the_configuration()
    {
        var configuration = await AnalyseAsync(new EchoChatClient(), temperature: 0);

        var path = await ReportAsync(configuration);

        var english = await File.ReadAllTextAsync(path);
        var ukrainian = await File.ReadAllTextAsync(BilingualMarkdown.UkrainianPath(path));
        var calls = await CountAsync("SELECT count(*) FROM analysis_runs WHERE settings_hash = $1", configuration.SettingsHash);
        var quotes = await CountAsync("SELECT count(*) FROM arguments JOIN analysis_runs USING (run_id) WHERE settings_hash = $1", configuration.SettingsHash);
        var exact = await CountAsync("SELECT count(*) FROM arguments JOIN analysis_runs USING (run_id) WHERE settings_hash = $1 AND verification = 'exact'", configuration.SettingsHash);
        Assert.Matches(@"^2026-11-16-([0-9a-f]{7}|dev)-speech-analysis-v2-qwen3-8b-t0\.md$", Path.GetFileName(path));
        Assert.Equal(Path.Combine(_reports.FullName, "en", Path.GetFileName(path)), path);
        Assert.StartsWith($"**English** · [Українська](../uk/{Path.GetFileName(path)})\n\n# Speech analysis: ollama:qwen3:8b, prompt speech-analysis.v2 (2.0.0), T = 0, k = 1", english, StringComparison.Ordinal);
        Assert.StartsWith($"[English](../en/{Path.GetFileName(path)}) · **Українська**\n\n# Аналіз промов: ollama:qwen3:8b, промпт speech-analysis.v2 (2.0.0), T = 0, k = 1", ukrainian, StringComparison.Ordinal);
        Assert.Contains("| Invalid output | ≤ 1.0 % | 0.0 % | ✅ |", english, StringComparison.Ordinal);
        Assert.Contains("| Невалідний вихід | ≤ 1.0 % | 0.0 % | ✅ |", ukrainian, StringComparison.Ordinal);
        Assert.Matches(@"\| \*\*total\*\* \| families: 1 \| \d+ \| \d+ \| \d+ \| 0 \| 0 \|", english);
        Assert.Matches(@"\| \*\*разом\*\* \| сімей: 1 \| \d+ \| \d+ \| \d+ \| 0 \| 0 \|", ukrainian);
        foreach (var report in new[] { english, ukrainian })
        {
            Assert.Contains($"| {calls} | {calls} | 0 | 0 | 0 | 0.0 % |", report, StringComparison.Ordinal);
            Assert.Contains($"| {quotes} | {exact} | 0 | {quotes - exact} |", report, StringComparison.Ordinal);
            Assert.Equal(AnalysisReportStage.Examples, Regex.Count(report, "^### ", RegexOptions.Multiline));
        }
    }

    [Fact]
    public async Task Speech_whose_every_run_is_invalid_counts_against_the_gate()
    {
        // The first speech answers garbled twice: invalid after the repair attempt.
        var configuration = await AnalyseAsync(new EchoChatClient { Garble = n => n is 1 or 2 }, temperature: 0.3);

        var report = await File.ReadAllTextAsync(BilingualMarkdown.UkrainianPath(await ReportAsync(configuration)));

        var calls = await CountAsync("SELECT count(*) FROM analysis_runs WHERE settings_hash = $1", configuration.SettingsHash);
        Assert.Contains($"| {calls} | {calls - 1} | 0 | 1 | 0 |", report, StringComparison.Ordinal);
        Assert.Matches(@"\| Невалідний вихід \| ≤ 1\.0 % \| \d+\.\d % \| ❌ \|", report);
        Assert.Matches(@"\| \*\*разом\*\* \| сімей: 1 \| \d+ \| \d+ \| \d+ \| 1 \| 0 \|", report);
    }

    [Fact]
    public async Task Configuration_without_runs_is_an_error()
    {
        var configuration = AnalysisConfigurations.Ollama("qwen3:8b", new AnalysisSettings(0.9), PromptCatalog.Current);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ReportAsync(configuration));
    }

    private async Task<AnalysisConfiguration> AnalyseAsync(EchoChatClient model, double temperature)
    {
        var store = new AnalysisStore(_database.Contexts());
        var settings = new AnalysisSettings(temperature);
        await new AnalyzeStage(store, model, TimeProvider.System, NullLogger<AnalyzeStage>.Instance)
            .RunAsync(new AnalyzeRequest(["5599"], "qwen3:8b", settings, Runs: 1), CancellationToken.None);
        await new VerifyQuotesStage(store, NullLogger<VerifyQuotesStage>.Instance).RunAsync(CancellationToken.None);
        return AnalysisConfigurations.Ollama("qwen3:8b", settings, PromptCatalog.Current);
    }

    private Task<string> ReportAsync(AnalysisConfiguration configuration) =>
        new AnalysisReportStage(new ReportStore(_database.Contexts()), new AnalysisReviewStore(_database.Contexts()),
                new FixedTime(new DateTimeOffset(2026, 11, 16, 18, 0, 0, TimeSpan.Zero)), NullLogger<AnalysisReportStage>.Instance)
            .RunAsync(configuration, _reports, CancellationToken.None);

    private async Task<long> CountAsync(string sql, string settingsHash)
    {
        await using var command = _database.CreateCommand(sql);
        command.Parameters.AddWithValue(settingsHash);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
