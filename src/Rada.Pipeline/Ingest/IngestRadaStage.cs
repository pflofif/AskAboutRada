using Microsoft.Extensions.Logging;
using Rada.Core.Factions;
using Rada.Core.OpenData;
using Rada.Data.Ingest;
using Rada.Data.Provenance;
using Rada.Pipeline.Fetch;
using Rada.Pipeline.Ingest.OpenData;
using Rada.Pipeline.Review;

namespace Rada.Pipeline.Ingest;

/// <summary>
/// <c>ingest-rada</c>: deputies, factions, the agenda and bills, then every chronology day whose
/// file changed since the last run (all of them with <c>--force</c>). Deputies go first because
/// roll-call records point at them.
/// </summary>
public sealed partial class IngestRadaStage(
    OpenDataStore store,
    IngestedFiles ingestedFiles,
    ProvenanceStore provenance,
    ILogger<IngestRadaStage> logger)
{
    private const string Source = "rada";
    private const int Convocation = 9;

    public async Task<IReadOnlyDictionary<string, object>> RunAsync(
        DirectoryInfo dataDirectory, DirectoryInfo reviewDirectory, bool force, CancellationToken cancellationToken)
    {
        var manifest = await SourceFiles.RequireManifestAsync(dataDirectory, cancellationToken);
        await provenance.EnsureSnapshotAsync(Source, manifest.Rada.Version, manifest.CreatedAt, DataManifest.Serialize(manifest.Rada), cancellationToken);

        var root = Path.Combine(dataDirectory.FullName, Source);
        var ingested = force ? new Dictionary<string, string>() : await ingestedFiles.GetAsync(Source, cancellationToken);
        var stats = new Dictionary<string, object> { ["snapshot"] = manifest.Rada.Version };
        string At(string relative) => Path.Combine(root, relative);

        var deputyFiles = await DescribeAsync(dataDirectory, cancellationToken, At("ppz/dict/mps.json"), At("mps/mps09-data-json/mps09-data.json"));
        if (deputyFiles.Any(f => f.IsNew(ingested)))
        {
            var (roster, issues) = DeputyRoster.Build(
                OpenDataReader.ReadVoteIdentities(At("ppz/dict/mps.json")),
                OpenDataReader.ReadDeputyProfiles(At("mps/mps09-data-json/mps09-data.json")));
            await store.WriteDeputiesAsync(roster, deputyFiles, cancellationToken);
            await ReviewCsv.WriteAsync(reviewDirectory, "deputy_id_issues.csv", ["rada_id", "id_name", "portal_id", "profile_name", "resolution"],
                issues.Select(i => (IReadOnlyList<object?>)[i.RadaId, i.IdName, i.PortalId, i.ProfileName, i.Resolution]), cancellationToken);
            var withoutProfile = roster.Count(r => r.Profile is null);
            LogDeputies(logger, roster.Count, withoutProfile, issues.Count);
            stats["roll_call_ids"] = roster.Count;
            stats["roll_call_ids_without_profile"] = withoutProfile;
            stats["deputy_id_issues"] = issues.Count;
        }

        var factionFiles = await DescribeAsync(dataDirectory, cancellationToken, At("ppz/dict/factions.json"));
        if (factionFiles.Any(f => f.IsNew(ingested)))
        {
            await store.WriteFactionsAsync(OpenDataReader.ReadFactions(At("ppz/dict/factions.json")), factionFiles, cancellationToken);
        }

        // Memberships name deputies and factions, so a change in either dictionary rebuilds them too.
        var membershipFiles = await DescribeAsync(dataDirectory, cancellationToken,
            At("mps/mps-trans_fr.csv"), At("ppz/dict/mps.json"), At("ppz/dict/factions.json"));
        var membershipsChanged = membershipFiles.Any(f => f.IsNew(ingested));
        if (membershipsChanged)
        {
            var (memberships, issues) = FactionHistory.Build(
                OpenDataReader.ReadFactionTransitions(At("mps/mps-trans_fr.csv")),
                OpenDataReader.ReadVoteIdentities(At("ppz/dict/mps.json")),
                OpenDataReader.ReadFactions(At("ppz/dict/factions.json")),
                Convocation);
            await store.WriteFactionMembershipsAsync(memberships, membershipFiles, cancellationToken);
            await ReviewCsv.WriteAsync(reviewDirectory, "faction_membership_issues.csv", ["full_name", "faction", "from", "to", "problem"],
                issues.Select(i => (IReadOnlyList<object?>)[i.FullName, i.FactionName, i.From, i.To, i.Problem]), cancellationToken);
            var members = memberships.Select(m => m.RadaId).Distinct().Count();
            LogMemberships(logger, memberships.Count, members, issues.Count);
            stats["faction_memberships"] = memberships.Count;
            stats["faction_membership_issues"] = issues.Count;
        }

        var agendaFiles = await DescribeAsync(dataDirectory, cancellationToken, At("ppz/dict/agendas_9_skl-json/agendas_9_skl.json"));
        if (agendaFiles.Any(f => f.IsNew(ingested)))
        {
            var agenda = OpenDataReader.ReadAgenda(At("ppz/dict/agendas_9_skl-json/agendas_9_skl.json"));
            await store.WriteAgendaAsync(agenda.Questions, agendaFiles, cancellationToken);
            await ReviewCsv.WriteAsync(reviewDirectory, "agenda_conflicts.csv", ["question_id", "agenda_date", "number", "title"],
                agenda.Conflicts.Select(c => (IReadOnlyList<object?>)[c.QuestionId, c.AgendaDate, c.Number, c.Title]), cancellationToken);
            LogAgenda(logger, agenda.Questions.Count, agenda.Conflicts.Count);
            stats["agenda_questions"] = agenda.Questions.Count;
            stats["agenda_conflicts"] = agenda.Conflicts.Count;
        }

        var billFiles = await DescribeAsync(dataDirectory, cancellationToken,
            At("zpr/bills_main-skl9-json/bills_main-skl9.json"), At("zpr/bills_passings-skl9/bills_passings-skl9.csv"));
        if (billFiles.Any(f => f.IsNew(ingested)))
        {
            var bills = OpenDataReader.ReadBills(At("zpr/bills_main-skl9-json/bills_main-skl9.json"));
            var dropped = await store.WriteBillsAsync(bills, OpenDataReader.ReadBillPassings(At("zpr/bills_passings-skl9/bills_passings-skl9.csv")), billFiles, cancellationToken);
            stats["bills"] = bills.Count;
            stats["passings_of_unknown_bills"] = dropped;
        }

        var radaIds = await store.ReadRadaIdsAsync(cancellationToken);
        int read = 0, skipped = 0, placeholders = 0;
        var days = Directory.EnumerateFiles(At("ppz/chron-json"), "*.json").Order(StringComparer.Ordinal).ToList();
        foreach (var path in days)
        {
            var file = await SourceFiles.DescribeAsync(Source, dataDirectory, path, cancellationToken);
            if (!file.IsNew(ingested))
            {
                skipped++;
                continue;
            }

            var day = OpenDataReader.ReadChronologyDay(path);
            var unknown = day.Questions
                .SelectMany(q => q.Events)
                .SelectMany(e => e.Result?.Records ?? [])
                .Select(r => r.RadaId)
                .Where(id => !radaIds.Contains(id))
                .ToHashSet();
            placeholders += await store.AddUnknownDeputiesAsync(unknown, cancellationToken);
            radaIds.UnionWith(unknown);

            await store.WriteChronologyDayAsync(day, file, cancellationToken);
            if (++read % 50 == 0)
            {
                LogProgress(logger, read, days.Count - skipped);
            }
        }

        LogChronology(logger, read, skipped, placeholders);
        stats["chronology_days_read"] = read;
        stats["chronology_days_unchanged"] = skipped;
        stats["placeholder_deputies"] = placeholders;

        if (membershipsChanged || read > 0)
        {
            var mismatches = await store.ReadFactionCodeMismatchesAsync(cancellationToken);
            await ReviewCsv.WriteAsync(reviewDirectory, "faction_code_mismatches.csv",
                ["rada_id", "full_name", "roll_call_faction_code", "official_faction_code", "first_vote", "last_vote", "records"],
                mismatches.Select(m => (IReadOnlyList<object?>)[m.RadaId, m.FullName, m.RollCallCode, m.OfficialCode, m.First, m.Last, m.Records]),
                cancellationToken);
            var records = mismatches.Sum(m => m.Records);
            var deputies = mismatches.Select(m => m.RadaId).Distinct().Count();
            LogMismatches(logger, records, deputies);
            stats["faction_code_mismatched_records"] = records;
        }

        return stats;
    }

    private static async Task<IReadOnlyList<SourceFile>> DescribeAsync(DirectoryInfo dataDirectory, CancellationToken cancellationToken, params string[] paths)
    {
        var files = new List<SourceFile>(paths.Length);
        foreach (var path in paths)
        {
            files.Add(await SourceFiles.DescribeAsync(Source, dataDirectory, path, cancellationToken));
        }

        return files;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deputies: {Ids} roll-call ids, {WithoutProfile} without a profile; {Issues} id claims rejected or repaired (data/review/deputy_id_issues.csv)")]
    private static partial void LogDeputies(ILogger logger, int ids, int withoutProfile, int issues);

    [LoggerMessage(Level = LogLevel.Information, Message = "Faction memberships: {Memberships} for {Deputies} roll-call ids; {Issues} rows left out (data/review/faction_membership_issues.csv)")]
    private static partial void LogMemberships(ILogger logger, int memberships, int deputies, int issues);

    [LoggerMessage(Level = LogLevel.Information, Message = "Roll-call faction codes: {Records} records of {Deputies} deputies differ from the official membership at the time of the vote (data/review/faction_code_mismatches.csv)")]
    private static partial void LogMismatches(ILogger logger, long records, int deputies);

    [LoggerMessage(Level = LogLevel.Information, Message = "Agenda: {Questions} questions; {Conflicts} repeated ids with different content (data/review/agenda_conflicts.csv)")]
    private static partial void LogAgenda(ILogger logger, int questions, int conflicts);

    [LoggerMessage(Level = LogLevel.Information, Message = "Chronology: {Done} of {Total} days")]
    private static partial void LogProgress(ILogger logger, int done, int total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Chronology: {Read} days read, {Skipped} unchanged; {Placeholders} roll-call ids missing from the dictionaries got placeholder deputies")]
    private static partial void LogChronology(ILogger logger, int read, int skipped, int placeholders);
}
