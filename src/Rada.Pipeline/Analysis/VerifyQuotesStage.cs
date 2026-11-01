using System.Text.Json;
using Microsoft.Extensions.Logging;
using Rada.Analysis;
using Rada.Core.Analysis;
using Rada.Data;
using Rada.Data.Analysis;

namespace Rada.Pipeline.Analysis;

/// <summary>
/// <c>verify-quotes</c> (design M3 §10–11): for each configuration with runs, checks the quotes of every valid run
/// against the speech as it is now and tallies the stance of each speech, then replaces the configuration's stances and
/// arguments. A run belongs to a speech whose current input it was made for; runs of inputs that no speech renders
/// any more (the speech changed) are counted and left alone. Deterministic, and it makes no calls.
/// </summary>
public sealed partial class VerifyQuotesStage(AnalysisStore store, ILogger<VerifyQuotesStage> logger)
{
    public async Task<IReadOnlyDictionary<string, object>> RunAsync(CancellationToken cancellationToken)
    {
        var stats = new Dictionary<string, object>();
        var factions = await store.ReadFactionNamesAsync(cancellationToken);
        foreach (var configuration in await store.ReadConfigurationsAsync(cancellationToken))
        {
            var name = $"{configuration.Model} {configuration.PromptVersion} {configuration.SettingsHash[..8]}";
            if (PromptCatalog.Find(configuration.PromptHash) is not { } prompt)
            {
                LogUnknownPrompt(logger, name);
                stats[name] = "prompt not in the catalog";
                continue;
            }

            var runs = await store.ReadRunsAsync(configuration, cancellationToken);
            var runsByInput = runs.GroupBy(r => r.InputHash, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            var families = await store.ReadRunFamiliesAsync(configuration, cancellationToken);
            var items = await store.ReadItemsAsync(families, AnalysisScope.SpeechTypes, AnalysisScope.MinWords, cancellationToken);

            var stances = new List<StanceRow>();
            var arguments = new List<ArgumentRow>();
            var verifiedInputs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                var speech = PreparedSpeech.Prepare(item, factions, prompt);
                if (!runsByInput.TryGetValue(speech.InputHash, out var speechRuns))
                {
                    continue;
                }

                var outputs = speechRuns.Select(r => new RunOutput(r.RunNo, JsonSerializer.Deserialize(r.Output, AnalysisJson.Compact.SpeechAnalysisOutput)!)).ToList();
                var verdict = SpeechVerdicts.Build(speech.Paragraphs, outputs)!;
                var byRunNo = speechRuns.ToDictionary(r => r.RunNo);
                stances.Add(new StanceRow(item.SpeechId, speech.InputHash, verdict.Stance, verdict.Rationale, byRunNo[verdict.Stance.RepresentativeRunNo].RunId));

                // A run's arguments once, even when two speeches render the same input.
                if (verifiedInputs.Add(speech.InputHash))
                {
                    arguments.AddRange(verdict.Arguments.Select(a =>
                        new ArgumentRow(byRunNo[a.RunNo].RunId, a.Ord, byRunNo[a.RunNo].SpeechId, a.Argument, a.Check, a.SegmentId)));
                }
            }

            await store.ReplaceVerdictsAsync(configuration, stances, arguments, cancellationToken);

            var rejected = arguments.Count(a => a.Check.Verification == QuoteVerification.Rejected);
            var detached = runsByInput.Where(r => !verifiedInputs.Contains(r.Key)).Sum(r => r.Value.Count);
            stats[name] = new Dictionary<string, object>
            {
                ["runs_ok"] = runs.Count,
                ["runs_of_changed_speeches"] = detached,
                ["speeches"] = stances.Count,
                ["labels"] = Counts(stances.Select(s => DbCodes.Of(s.Result.Label))),
                ["targets"] = Counts(stances.Select(s => DbCodes.Of(s.Result.Target))),
                ["arguments"] = arguments.Count,
                ["quotes"] = Counts(arguments.Select(a => DbCodes.Of(a.Check.Verification))),
                ["rejected_reasons"] = Counts(arguments.Where(a => a.Check.Reason is not null).Select(a => a.Check.Reason!)),
                ["rejected_share"] = arguments.Count == 0 ? 0 : Math.Round((double)rejected / arguments.Count, 4),
            };
            LogVerified(logger, name, stances.Count, arguments.Count, rejected, arguments.Count == 0 ? 0 : (double)rejected / arguments.Count, detached);
        }

        return stats;
    }

    private static SortedDictionary<string, int> Counts(IEnumerable<string> values) =>
        new(values.GroupBy(v => v, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal), StringComparer.Ordinal);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Configuration}: {Speeches} speeches with a stance, {Arguments} arguments, {Rejected} quotes rejected ({Share:P1}); {Detached} runs belong to speeches that changed")]
    private static partial void LogVerified(ILogger logger, string configuration, int speeches, int arguments, int rejected, double share, int detached);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Configuration}: its prompt is not in the catalog any more, so its quotes are left as they were")]
    private static partial void LogUnknownPrompt(ILogger logger, string configuration);
}
