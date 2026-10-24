using System.Globalization;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using Rada.Core.OpenData;

namespace Rada.Pipeline.Ingest.OpenData;

/// <summary>An agenda id listed more than once with different content, a data error to review.</summary>
public sealed record AgendaConflict(long QuestionId, DateOnly AgendaDate, string? Number, string Title);

public sealed record AgendaPlan(IReadOnlyList<AgendaQuestion> Questions, IReadOnlyList<AgendaConflict> Conflicts);

/// <summary>Readers for the Rada open data files listed in <see cref="Fetch.RadaOpenDataCatalog"/>.</summary>
public static class OpenDataReader
{
    private const string DayFormat = "dd.MM.yyyy";
    private const string TimeFormat = "dd.MM.yyyy HH:mm:ss";

    /// <summary><c>ppz/dict/mps.json</c>: every roll-call id with the name it carried.</summary>
    public static IReadOnlyList<VoteIdentity> ReadVoteIdentities(string path)
    {
        using var json = OpenDataJson.Load(path);
        return [.. json.RootElement.Array("mp").Select(mp => new VoteIdentity(mp.Int("id_mp")!.Value, mp.Text("name")!))];
    }

    /// <summary>
    /// <c>mps/mps09-data.json</c>. A deputy who changed their surname has <c>rada_id</c> "134|450"
    /// and appears twice; the duplicate is dropped.
    /// </summary>
    public static IReadOnlyList<DeputyProfile> ReadDeputyProfiles(string path)
    {
        using var json = OpenDataJson.Load(path);
        var profiles = new Dictionary<int, DeputyProfile>();
        foreach (var mp in json.RootElement.EnumerateArray())
        {
            var portalId = mp.Int("id")!.Value;
            if (profiles.ContainsKey(portalId))
            {
                continue;
            }

            var radaIds = (mp.Text("rada_id") ?? "")
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(id => int.Parse(id, NumberStyles.Integer, CultureInfo.InvariantCulture))
                .ToList();

            profiles[portalId] = new DeputyProfile(
                portalId,
                radaIds,
                mp.Text("last_name")!,
                mp.Text("first_name")!,
                mp.Text("second_name"),
                mp.Text("full_name")!,
                mp.Date("birthday", "yyyy-MM-dd"),
                mp.Text("photo_id"),
                mp.Date("date_begin", "yyyy-MM-dd"),
                mp.Date("date_end", "yyyy-MM-dd"),
                mp.Text("anketa_url"));
        }

        return [.. profiles.Values];
    }

    /// <summary><c>ppz/dict/factions.json</c>: code 0 is "Позафракційні", type 0 a faction, type 1 a group.</summary>
    public static IReadOnlyList<Faction> ReadFactions(string path)
    {
        using var json = OpenDataJson.Load(path);
        return [.. json.RootElement.Array("faction").Select(f =>
        {
            var code = f.Int("id")!.Value;
            var kind = code == 0 ? FactionKind.None : f.Int("type") == 1 ? FactionKind.Group : FactionKind.Faction;
            return new Faction(code, f.Text("name")!, kind);
        })];
    }

    /// <summary>
    /// <c>ppz/dict/agendas_9_skl.json</c>. The dictionary is the plan, not what happened, and it
    /// lists some ids twice; the first occurrence wins and differing repeats are reported.
    /// </summary>
    public static AgendaPlan ReadAgenda(string path)
    {
        using var json = OpenDataJson.Load(path);
        var questions = new Dictionary<long, AgendaQuestion>();
        var conflicts = new List<AgendaConflict>();
        foreach (var day in json.RootElement.Array("agenda"))
        {
            var date = day.Date("date_agenda", DayFormat) ?? throw new InvalidDataException("An agenda day has no date.");
            foreach (var q in day.Array("question"))
            {
                var number = q.Text("number_question") is { } n && n != "0" ? n : null;
                var question = new AgendaQuestion(
                    q.Long("id_question")!.Value,
                    date,
                    number,
                    q.Text("init_question") is { } init && init != "0" ? init : null,
                    q.Text("name_question") ?? "",
                    [.. q.Array("reporter_question").Select(ReadReporter).OfType<Reporter>()]);

                if (!questions.TryGetValue(question.QuestionId, out var first))
                {
                    questions[question.QuestionId] = question;
                }
                else if (first.Number != question.Number || first.Title != question.Title)
                {
                    conflicts.Add(new AgendaConflict(question.QuestionId, date, number, question.Title));
                }
            }
        }

        return new AgendaPlan([.. questions.Values], conflicts);
    }

    private static Reporter? ReadReporter(JsonElement reporter) => reporter.Text("type_reporter") switch
    {
        "D" or "S" => new Reporter(reporter.Text("type_reporter")![0], reporter.Text("who_reporter"), reporter.Text("name_reporter") ?? ""),
        _ => null,
    };

    /// <summary>
    /// One day of <c>ppz/chron-json/DDMMYYYY.json</c>. A question can be taken up several times a
    /// day (a bill and its alternatives are debated together), so each entry is one visit and
    /// event numbers run through the whole day.
    /// </summary>
    public static ChronDay ReadChronologyDay(string path)
    {
        using var json = OpenDataJson.Load(path);
        var root = json.RootElement;
        var date = root.Date("date_agenda", DayFormat) ?? throw new InvalidDataException($"{path} has no date_agenda.");
        var ord = 0;
        var questions = root.Array("question").Select(q => new ChronQuestion(
            q.Long("id_question")!.Value,
            q.DateTime("date_question", TimeFormat),
            [.. q.Array("event_question").Select(e => ReadEvent(e, ++ord))]));
        return new ChronDay(date, [.. questions]);
    }

    private static ChronEvent ReadEvent(JsonElement e, int ord)
    {
        var kind = e.Int("type_event") switch
        {
            0 => ChronEventKind.Vote,
            1 => ChronEventKind.Registration,
            3 => ChronEventKind.OpenVote,
            8 => ChronEventKind.Speech,
            _ => ChronEventKind.Other,
        };

        var result = e.Array("result_event").FirstOrDefault();
        VoteResult? vote = result.ValueKind == JsonValueKind.Object && result.Int("id_event") is { } voteEventId
            ? new VoteResult(
                voteEventId,
                result.Int("for"),
                result.Int("against"),
                result.Int("abstain"),
                result.Int("not_voting"),
                result.Int("absent"),
                result.Int("presence"),
                result.Int("total"),
                result.Int("voting_result") switch { 1 => true, 0 => false, _ => null },
                [.. result.Array("result_by_name").Select(r => new VoteRecord(r.Int("id_mp")!.Value, r.Int("faction") ?? 0, r.Int("result")!.Value))])
            : null;

        return new ChronEvent(
            ord,
            e.DateTime("date_event", TimeFormat) ?? throw new InvalidDataException("A chronology event has no time."),
            kind,
            e.Text("name_event") ?? "",
            vote);
    }

    /// <summary><c>zpr/bills_main-skl9.json</c>. Numbers come as integers or strings.</summary>
    public static IReadOnlyList<Bill> ReadBills(string path)
    {
        using var json = OpenDataJson.Load(path);
        return [.. json.RootElement.EnumerateArray().Select(b => new Bill(
            b.Int("bill_id")!.Value,
            b.Text("number")!,
            b.Text("type") ?? "",
            b.Text("title") ?? "",
            b.Date("registrationDate", "yyyy-MM-dd"),
            b.Text("subject"),
            b.Text("rubric"),
            b.Text("currentPhase_title"),
            b.Date("currentPhase_date", "yyyy-MM-dd"),
            b.Text("url")))];
    }

    /// <summary><c>zpr/bills_passings-skl9.csv</c>: bill_id, passing_date, passing_title (titles may contain commas).</summary>
    public static IReadOnlyList<BillPassing> ReadBillPassings(string path)
    {
        using var parser = Csv(path);
        var header = parser.ReadFields() ?? [];
        var (billId, date, title) = (Column(header, path, "bill_id"), Column(header, path, "passing_date"), Column(header, path, "passing_title"));

        var passings = new List<BillPassing>();
        while (parser.ReadFields() is { } fields)
        {
            passings.Add(new BillPassing(
                int.Parse(fields[billId], NumberStyles.Integer, CultureInfo.InvariantCulture),
                DateOnly.ParseExact(fields[date], "yyyy-MM-dd", CultureInfo.InvariantCulture),
                fields[title].Trim()));
        }

        return passings;
    }

    /// <summary>
    /// <c>mps/mps-trans_fr.csv</c>: num, convocation, full_name, fra_name, date_in, date_out, one row
    /// per membership. Times are Kyiv local time; an empty date_out means the membership lasts.
    /// </summary>
    public static IReadOnlyList<FactionTransition> ReadFactionTransitions(string path)
    {
        using var parser = Csv(path);
        var header = parser.ReadFields() ?? [];
        var (convocation, name, faction, from, to) = (Column(header, path, "convocation"), Column(header, path, "full_name"),
            Column(header, path, "fra_name"), Column(header, path, "date_in"), Column(header, path, "date_out"));

        var transitions = new List<FactionTransition>();
        while (parser.ReadFields() is { } fields)
        {
            transitions.Add(new FactionTransition(
                int.Parse(fields[convocation], NumberStyles.Integer, CultureInfo.InvariantCulture),
                fields[name].Trim(),
                fields[faction].Trim(),
                TransitionTime(fields[from]) ?? throw new InvalidDataException($"{path}: a membership of {fields[name]} has no start."),
                TransitionTime(fields[to])));
        }

        return transitions;
    }

    private static DateTime? TransitionTime(string text) => text.Trim() is { Length: > 0 } value
        ? System.DateTime.ParseExact(value, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
        : null;

    private static TextFieldParser Csv(string path)
    {
        var parser = new TextFieldParser(path, System.Text.Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(",");
        return parser;
    }

    private static int Column(string[] header, string path, string name) =>
        Array.IndexOf(header, name) is var i and >= 0 ? i : throw new InvalidDataException($"{path} has no column {name}.");
}
