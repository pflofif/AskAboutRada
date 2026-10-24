using Rada.Core.ParlaMint;
using Rada.Pipeline.Ingest.ParlaMint;

namespace Rada.Pipeline.Tests.Ingest;

public class SittingReaderTests
{
    private static readonly SittingTranscript FirstReading = SittingReader.Read(Fixtures.Path("parlamint/2021/ParlaMint-UA_2021-07-01-m1.xml"));
    private static readonly SittingTranscript SecondReading = SittingReader.Read(Fixtures.Path("parlamint/2021/ParlaMint-UA_2021-09-23-m0.xml"));

    [Fact]
    public void Reads_sitting_header()
    {
        var sitting = FirstReading.Sitting;

        Assert.Equal("ParlaMint-UA_2021-07-01-m1", sitting.SittingId);
        Assert.Equal(new DateOnly(2021, 7, 1), sitting.Date);
        Assert.Equal(1, sitting.MeetingNo);
        Assert.Equal(9, sitting.Term);
        Assert.StartsWith("https://www.rada.gov.ua/meeting/stenogr/", sitting.SourceUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void Reads_every_utterance_and_paragraph_in_order()
    {
        Assert.Equal(159, FirstReading.Utterances.Count);
        Assert.Equal(520, FirstReading.Utterances.Sum(u => u.Segments.Count));
        Assert.Equal(FirstReading.Utterances.Select(u => u.Ord).Order(), FirstReading.Utterances.Select(u => u.Ord));
        Assert.All(FirstReading.Utterances, u => Assert.Equal(Enumerable.Range(1, u.Segments.Count), u.Segments.Select(s => s.Ord)));
    }

    [Fact]
    public void Reads_speaker_and_role()
    {
        var chair = FirstReading.Utterances.Single(u => u.UtteranceId == "ParlaMint-UA_2021-07-01-m1.u101");
        var rapporteur = FirstReading.Utterances.Single(u => u.UtteranceId == "ParlaMint-UA_2021-07-01-m1.u102");

        Assert.Equal("ДмитроОлександровичРазумков.1983", chair.PersonId);
        Assert.Equal(SpeakerRole.Chair, chair.Role);
        Assert.Equal("ДенисЛеонтійовичМалюська.1981", rapporteur.PersonId);
        Assert.Equal(SpeakerRole.Regular, rapporteur.Role);
        Assert.StartsWith("Доброго дня, колеги!", rapporteur.Segments[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Utterances_carry_the_last_time_mark()
    {
        Assert.All(FirstReading.Utterances, u => Assert.NotNull(u.StartedAt));
        Assert.All(FirstReading.Utterances, u => Assert.Equal(new DateOnly(2021, 7, 1), DateOnly.FromDateTime(u.StartedAt!.Value)));
        Assert.Contains(FirstReading.Utterances, u => u.TimeExact);
        Assert.Equal(FirstReading.Utterances.Select(u => u.StartedAt).Order(), FirstReading.Utterances.Select(u => u.StartedAt));
    }

    [Fact]
    public void Inline_stage_directions_leave_the_text_and_become_notes()
    {
        const string segmentId = "ParlaMint-UA_2021-09-23-m0.u7.p3";
        var segment = SecondReading.Utterances.SelectMany(u => u.Segments).Single(s => s.SegmentId == segmentId);

        Assert.Equal(
            "Шановні колеги, надійшла пропозиція застосувати до законопроекту 5599 процедуру ad hoc зі скороченням строків надання законопроекту народним депутатам. Одну секундочку.",
            segment.Text);
        var note = Assert.Single(SecondReading.Notes, n => n.SegmentId == segmentId);
        Assert.Equal("vocal", note.Kind);
        Assert.Equal("(Шум у залі)", note.Text);
        Assert.Equal("ParlaMint-UA_2021-09-23-m0.u7", note.UtteranceId);
    }

    [Fact]
    public void Narration_between_utterances_is_kept_but_speaker_labels_are_not()
    {
        Assert.Contains(FirstReading.Notes, n => n.Kind == "narrative" && n.UtteranceId is null);
        Assert.DoesNotContain(FirstReading.Notes, n => n.Kind == "speaker");
    }
}
