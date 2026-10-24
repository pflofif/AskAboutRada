using System.Text;
using Rada.Core.OpenData;
using Rada.Pipeline.Ingest.OpenData;

namespace Rada.Pipeline.Tests.Ingest;

public class OpenDataReaderTests
{
    private static readonly ChronDay FirstReadingDay = OpenDataReader.ReadChronologyDay(Fixtures.Path("rada/ppz/chron-json/01072021.json"));

    [Fact]
    public void Chronology_has_speeches_and_votes_with_tallies_in_each_question()
    {
        Assert.Equal(new DateOnly(2021, 7, 1), FirstReadingDay.Date);

        // 5599 and its alternatives were debated together: the chronology visits 5599 twice that day.
        var visits = FirstReadingDay.Questions.Where(q => q.QuestionId == 20210701183).ToList();
        Assert.Equal(2, visits.Count);
        var events = visits.SelectMany(v => v.Events).ToList();

        var votes = events.Where(e => e.Kind == ChronEventKind.Vote).Select(e => e.Result!).ToList();
        Assert.Equal([14271, 14272, 14273, 14274], votes.Select(v => v.VoteEventId));

        var basis = votes.Single(v => v.VoteEventId == 14273);
        Assert.Equal((275, 39, true), (basis.For, basis.Against, basis.Adopted));
        Assert.True(basis.Records.Count > 400);
        Assert.All(basis.Records, r => Assert.InRange(r.Choice, VoteChoice.Absent, VoteChoice.Present));

        Assert.Contains(events, e => e.Kind == ChronEventKind.Speech && e.Result is null && e.Name == "Малюська Д. Л.");

        var dayOrder = FirstReadingDay.Questions.SelectMany(q => q.Events).Select(e => e.Ord).ToList();
        Assert.Equal(Enumerable.Range(1, dayOrder.Count), dayOrder);
    }

    [Fact]
    public void Chronology_in_cp1251_is_read_too()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var path = System.IO.Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Encoding.GetEncoding(1251).GetBytes("""
                {"date_agenda":"23.12.2021","question":[{"id_question":2021122301,"date_question":"23.12.2021 14:27:00",
                 "event_question":[{"date_event":"23.12.2021 14:27:27","name_event":"Стефанчук Р.О.","type_event":"8","result_event":[]}]}]}
                """));

            var day = OpenDataReader.ReadChronologyDay(path);

            var speech = Assert.Single(Assert.Single(day.Questions).Events);
            Assert.Equal(("Стефанчук Р.О.", ChronEventKind.Speech), (speech.Name, speech.Kind));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Agenda_links_questions_to_bill_numbers_and_reporters()
    {
        var agenda = OpenDataReader.ReadAgenda(Fixtures.Path("rada/ppz/dict/agendas_9_skl-json/agendas_9_skl.json"));

        var bill = agenda.Questions.Single(q => q.QuestionId == 20210701183);
        Assert.Equal(("5599", "П", new DateOnly(2021, 7, 1)), (bill.Number, bill.InitKind, bill.AgendaDate));

        var alternative = agenda.Questions.Single(q => q.QuestionId == 20210701186);
        Assert.Contains(alternative.Reporters, r => r is { Kind: 'D', Name: "МАЛЮСЬКА Денис Леонтійович" });
        Assert.Contains(alternative.Reporters, r => r.Kind == 'S');

        Assert.Contains(agenda.Questions, q => q.Number is null);
    }

    [Fact]
    public void Deputy_who_changed_surname_has_both_roll_call_ids()
    {
        var profiles = OpenDataReader.ReadDeputyProfiles(Fixtures.Path("rada/mps/mps09-data-json/mps09-data.json"));

        var skrypka = Assert.Single(profiles, p => p.FullName == "Скрипка Тетяна Василівна");
        Assert.Equal([134, 450], skrypka.RadaIds);
        Assert.Equal(profiles.Count, profiles.Select(p => p.PortalId).Distinct().Count());
        Assert.All(profiles, p => Assert.NotEmpty(p.RadaIds));
    }

    [Fact]
    public void Vote_identities_include_ids_missing_from_profiles()
    {
        var identities = OpenDataReader.ReadVoteIdentities(Fixtures.Path("rada/ppz/dict/mps.json"));

        Assert.Contains(identities, i => i is { RadaId: 134, FullName: "Рябуха Тетяна Василівна" });
        Assert.Contains(identities, i => i is { RadaId: 234, FullName: "Коваленко Анна Миколаївна" });
    }

    [Fact]
    public void Faction_codes_distinguish_factions_groups_and_non_affiliated()
    {
        var factions = OpenDataReader.ReadFactions(Fixtures.Path("rada/ppz/dict/factions.json"));

        Assert.Equal(FactionKind.None, factions.Single(f => f.Code == 0).Kind);
        Assert.Equal(FactionKind.Faction, factions.Single(f => f.Code == 1).Kind);
        Assert.Equal(FactionKind.Group, factions.Single(f => f.Code == 6).Kind);
    }

    [Fact]
    public void Faction_transitions_have_exact_times_and_open_ends()
    {
        var transitions = OpenDataReader.ReadFactionTransitions(Fixtures.Path("rada/mps/mps-trans_fr.csv"));

        var boyko = transitions.Where(t => t.FullName == "Бойко Юрій Анатолійович").OrderBy(t => t.From).ToList();
        Assert.Contains(boyko, t => t.FactionName.Contains("ОПОЗИЦІЙНА ПЛАТФОРМА", StringComparison.Ordinal) && t.To is not null);
        Assert.Null(boyko[^1].To);
        Assert.All(transitions, t => Assert.Equal(9, t.Convocation));
        Assert.Contains(transitions, t => t.FactionName == "Депутатська група \"Партія \"За майбутнє\"");
    }

    [Fact]
    public void Bills_and_their_passage_are_read()
    {
        var bills = OpenDataReader.ReadBills(Fixtures.Path("rada/zpr/bills_main-skl9-json/bills_main-skl9.json"));
        var passings = OpenDataReader.ReadBillPassings(Fixtures.Path("rada/zpr/bills_passings-skl9/bills_passings-skl9.csv"));

        var main = bills.Single(b => b.Number == "5599");
        Assert.Equal("Проект Закону", main.Type);
        Assert.Contains(bills, b => b.Number == "5599-П3");
        Assert.Contains(passings, p => p.BillId == main.BillId);
        Assert.All(passings, p => Assert.False(string.IsNullOrWhiteSpace(p.Title)));
    }
}
