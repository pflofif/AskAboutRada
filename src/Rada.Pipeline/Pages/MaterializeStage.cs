using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Rada.Core.Bills;
using Rada.Core.Pages;
using Rada.Data.Analysis;
using Rada.Data.Pages;

namespace Rada.Pipeline.Pages;

/// <summary>
/// <c>materialize</c>: faction tallies of every vote, then a page for every bill family with
/// debates and for every deputy (docs/en/api.md), with the analysis of speeches under <paramref name="pagesAnalysis"/>
/// (M3), also stored apart for the speech pages. The API serves the pages as they are stored. Rebuilding replaces
/// all pages at once.
/// </summary>
/// <param name="pagesAnalysis">The configuration whose analyses the pages show; none when <c>null</c>.</param>
public sealed partial class MaterializeStage(
    MaterializeStore store, TimeProvider time, ILogger<MaterializeStage> logger, AnalysisConfiguration? pagesAnalysis = null)
{
    /// <summary>Where the faction at a moment comes from, recorded in every page.</summary>
    public const string FactionSource = "mps-trans_fr";

    public async Task<IReadOnlyDictionary<string, object>> RunAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();

        var (tallies, uncovered) = await store.RefreshTalliesAsync(cancellationToken);
        LogTallies(logger, tallies, uncovered);

        var provenance = await ProvenanceAsync(cancellationToken);
        var sources = await store.ReadSourcesAsync(null, provenance, pagesAnalysis, cancellationToken);
        var builder = new PageBuilder(sources);
        var bills = await store.WriteBillPagesAsync(builder.Families.Select(builder.BuildBill), provenance, cancellationToken);
        LogPages(logger, "Bill", bills.Count, bills.TotalBytes, bills.LargestKey, bills.LargestBytes);
        var analyses = await store.WriteSpeechAnalysesAsync(builder.SpeechAnalyses(), cancellationToken);
        LogAnalyses(logger, analyses, pagesAnalysis?.Model ?? "none", pagesAnalysis?.PromptVersion ?? "", pagesAnalysis?.Settings ?? "");

        // Deputy totals need every roll-call record, so they are summed while the records stream in.
        var aggregator = new DeputyVoteAggregator(await store.ReadVotesAsync(cancellationToken), sources.Tallies);
        long records = 0;
        await foreach (var record in store.ReadRecordsAsync(cancellationToken))
        {
            aggregator.Add(record.RadaId, record.VoteEventId, record.Choice, record.FactionCode);
            records++;
        }

        var deputies = await store.WriteDeputyPagesAsync(
            builder.DeputyGroups.Select(g => builder.BuildDeputy(g, aggregator.Summary([.. g.Select(d => d.RadaId)]))),
            provenance, cancellationToken);
        LogPages(logger, "Deputy", deputies.Count, deputies.TotalBytes, deputies.LargestKey, deputies.LargestBytes);

        return new Dictionary<string, object>
        {
            ["faction_tallies"] = tallies,
            ["records_without_membership"] = uncovered,
            ["roll_call_records"] = records,
            ["bill_pages"] = bills.Count,
            ["bill_pages_bytes"] = bills.TotalBytes,
            ["largest_bill_page"] = bills.LargestKey,
            ["largest_bill_page_bytes"] = bills.LargestBytes,
            ["speech_analyses"] = analyses,
            ["deputy_pages"] = deputies.Count,
            ["deputy_pages_bytes"] = deputies.TotalBytes,
            ["largest_deputy_page"] = deputies.LargestKey,
            ["largest_deputy_page_bytes"] = deputies.LargestBytes,
            ["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 1),
        };
    }

    /// <summary>The page of the family a number belongs to, built from the database as it is now (the <c>bill</c> command).</summary>
    public async Task<BillPage> BuildBillAsync(string number, CancellationToken cancellationToken)
    {
        var family = BillNumber.Parse(number)?.FamilyKey ?? throw new InvalidOperationException($"{number} is not a bill registration number.");
        var builder = new PageBuilder(await store.ReadSourcesAsync([family], await ProvenanceAsync(cancellationToken), pagesAnalysis, cancellationToken));
        if (!builder.Families.Contains(family, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Bill family {family} has no debates.");
        }

        return builder.BuildBill(family).Page;
    }

    private async Task<PageProvenance> ProvenanceAsync(CancellationToken cancellationToken) =>
        new(PipelineInfo.Version, time.GetUtcNow(), await store.ReadSnapshotsAsync(cancellationToken), FactionSource);

    [LoggerMessage(Level = LogLevel.Information, Message = "Faction tallies: {Rows} rows; {Uncovered} roll-call records without a membership at the time of the vote")]
    private static partial void LogTallies(ILogger logger, int rows, long uncovered);

    [LoggerMessage(Level = LogLevel.Information, Message = "Speech analyses on the pages: {Count}, by {Model} {PromptVersion} {Settings}")]
    private static partial void LogAnalyses(ILogger logger, int count, string model, string promptVersion, string settings);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} pages: {Count}, {Bytes} bytes; largest {Key} ({LargestBytes} bytes)")]
    private static partial void LogPages(ILogger logger, string kind, int count, long bytes, string key, int largestBytes);
}
