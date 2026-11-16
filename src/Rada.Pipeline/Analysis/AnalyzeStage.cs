using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Rada.Analysis;
using Rada.Core.Analysis;
using Rada.Data;
using Rada.Data.Analysis;

namespace Rada.Pipeline.Analysis;

/// <param name="Families">Bill families (the number of the main bill); null for every family.</param>
/// <param name="Model">The model as Ollama names it, e.g. qwen3:8b.</param>
/// <param name="Runs">Runs per speech: k of design M3 §7.</param>
public sealed record AnalyzeRequest(
    IReadOnlyCollection<string>? Families, string Model, AnalysisSettings Settings, int Runs,
    int? MaxCalls = null, TimeSpan? MaxTime = null, bool DryRun = false);

/// <summary>
/// <c>analyze</c> (design M3 §10): calls the model for each speech of the selection and each run not yet made under
/// the same model, prompt and settings, and records every call at once, so a stopped run goes on from where it was.
/// Speeches over <see cref="AnalysisScope.MaxWords"/> words are not sent. Speeches with the same input share one call.
/// </summary>
public sealed partial class AnalyzeStage(AnalysisStore store, IChatClient chat, TimeProvider time, ILogger<AnalyzeStage> logger)
{
    /// <summary>Calls failing in a row before the run gives up: Ollama is down or the model is missing.</summary>
    public const int MaxConsecutiveErrors = 3;

    /// <summary>A call with the model entirely in VRAM (2026-10-25), for the estimate.</summary>
    private const int SecondsPerCall = 20;

    public async Task<IReadOnlyDictionary<string, object>> RunAsync(AnalyzeRequest request, CancellationToken cancellationToken)
    {
        var prompt = PromptCatalog.SpeechAnalysisV1;
        var configuration = AnalysisConfigurations.Ollama(request.Model, request.Settings, prompt);
        var items = await store.ReadItemsAsync(request.Families, AnalysisScope.SpeechTypes, AnalysisScope.MinWords, cancellationToken);
        var factions = await store.ReadFactionNamesAsync(cancellationToken);
        var planned = await store.ReadFinishedAsync(configuration, cancellationToken);

        var tooLong = items.Count(i => i.Words > AnalysisScope.MaxWords);
        var queue = new List<(PreparedSpeech Speech, int RunNo)>();
        foreach (var item in items.Where(i => i.Words <= AnalysisScope.MaxWords))
        {
            var speech = PreparedSpeech.Prepare(item, factions, prompt);
            for (var runNo = 1; runNo <= request.Runs; runNo++)
            {
                if (planned.Add((speech.InputHash, runNo)))
                {
                    queue.Add((speech, runNo));
                }
            }
        }

        var stats = new Dictionary<string, object>
        {
            ["model"] = configuration.Model,
            ["prompt_version"] = prompt.Version,
            ["settings"] = request.Settings.Json,
            ["runs"] = request.Runs,
            ["speeches"] = items.Count - tooLong,
            ["speeches_too_long"] = tooLong,
            ["calls_planned"] = queue.Count,
            ["dry_run"] = request.DryRun,
        };
        LogPlanned(logger, items.Count - tooLong, tooLong, request.Runs, queue.Count, (queue.Count * SecondsPerCall + 59) / 60);
        if (request.DryRun)
        {
            return stats;
        }

        var analyzer = new SpeechAnalyzer(chat, prompt, request.Settings);
        var deadline = request.MaxTime is { } maxTime ? time.GetUtcNow() + maxTime : DateTimeOffset.MaxValue;
        var counts = new Dictionary<AnalysisRunStatus, int>();
        int calls = 0, repaired = 0, consecutiveErrors = 0;
        long tokensIn = 0, tokensOut = 0, milliseconds = 0;
        var stoppedBy = "done";
        var vramChecked = false;
        foreach (var (speech, runNo) in queue)
        {
            if (calls == request.MaxCalls || time.GetUtcNow() >= deadline)
            {
                stoppedBy = calls == request.MaxCalls ? "max_calls" : "max_time";
                LogStopped(logger, stoppedBy, calls, queue.Count - calls);
                break;
            }

            KeepAwake.Ping();
            var call = await analyzer.AnalyzeAsync(speech.Message, speech.Paragraphs.Count, runNo, cancellationToken);
            (string? Output, string? RawOutput, string? Error) row = call switch
            {
                AnalysisOk ok => (JsonSerializer.Serialize(ok.Output, AnalysisJson.Compact.SpeechAnalysisOutput), null, null),
                AnalysisInvalid invalid => (null, invalid.RawOutput, invalid.Error),
                AnalysisFailed failed => (null, failed.RawOutput, failed.Error),
            };
            await store.WriteRunAsync(configuration, new AnalysisRun(
                speech.Item.SpeechId, speech.InputHash, speech.Item.TextHash, runNo, call.Status, call.Attempts,
                row.Output, row.RawOutput, row.Error, call.TokensIn, call.TokensOut, call.LatencyMs), cancellationToken);

            calls++;
            counts[call.Status] = counts.GetValueOrDefault(call.Status) + 1;
            repaired += call is AnalysisOk { Attempts: > 1 } ? 1 : 0;
            tokensIn += call.TokensIn ?? 0;
            tokensOut += call.TokensOut ?? 0;
            milliseconds += call.LatencyMs;
            var status = DbCodes.Of(call.Status);
            LogCall(logger, calls, queue.Count, speech.Item.SpeechId, runNo, status, call.Attempts, call.LatencyMs / 1000.0);

            if (!vramChecked && call is AnalysisOk)
            {
                vramChecked = true;
                await WarnIfPartlyOnCpuAsync(request.Model, cancellationToken);
            }

            if (call is not AnalysisFailed failure)
            {
                consecutiveErrors = 0;
            }
            else if (++consecutiveErrors == MaxConsecutiveErrors)
            {
                throw new InvalidOperationException(
                    $"{MaxConsecutiveErrors} calls in a row failed, the last with: {failure.Error} Is Ollama running, and is {request.Model} pulled? " +
                    "The calls made so far are recorded; the next run goes on from there.");
            }
        }

        stats["calls"] = calls;
        stats["ok"] = counts.GetValueOrDefault(AnalysisRunStatus.Ok);
        stats["ok_after_repair"] = repaired;
        stats["invalid"] = counts.GetValueOrDefault(AnalysisRunStatus.Invalid);
        stats["error"] = counts.GetValueOrDefault(AnalysisRunStatus.Error);
        stats["tokens_in"] = tokensIn;
        stats["tokens_out"] = tokensOut;
        stats["seconds_per_call"] = calls == 0 ? 0 : Math.Round(milliseconds / 1000.0 / calls, 1);
        stats["stopped_by"] = stoppedBy;
        return stats;
    }

    /// <summary>On a 6 GB GPU other programs can push part of the model to the CPU, and every call then takes twice as long.</summary>
    private async Task WarnIfPartlyOnCpuAsync(string model, CancellationToken cancellationToken)
    {
        if (chat.GetService<OllamaChatClient>() is { } ollama && await ollama.VramShareAsync(cancellationToken) is < 0.999 and var share)
        {
            LogPartlyOnCpu(logger, model, share);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Speeches} speeches to analyse ({TooLong} over the word limit are not sent), {Runs} run(s) each: {Calls} calls to make, about {Minutes} min with the model entirely in VRAM")]
    private static partial void LogPlanned(ILogger logger, int speeches, int tooLong, int runs, int calls, int minutes);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Done}/{Total} {SpeechId} run {RunNo}: {Status} after {Attempts} attempt(s), {Seconds:F1} s")]
    private static partial void LogCall(ILogger logger, int done, int total, string speechId, int runNo, string status, int attempts, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stopped by {Limit} after {Calls} calls; {Left} are left for the next run")]
    private static partial void LogStopped(ILogger logger, string limit, int calls, int left);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Only {Share:P0} of {Model} is in VRAM: calls will take about twice as long. Close what else uses the GPU, or let it run")]
    private static partial void LogPartlyOnCpu(ILogger logger, string model, double share);
}
