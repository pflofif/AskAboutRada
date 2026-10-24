using Rada.Core.Alignment;

namespace Rada.Core.Tests.Alignment;

public class TranscriptAlignerTests
{
    private static readonly DateTime Day = new(2021, 7, 1);

    private static DateTime At(int hour, int minute, int second = 0) => Day.AddHours(hour).AddMinutes(minute).AddSeconds(second);

    private static AlignUtterance U(string id, string? key, DateTime? at) => new(id, at, key is null ? new HashSet<string>() : new HashSet<string> { key });

    private static readonly QuestionVisit[] TwoQuestions = [new(1, At(17, 0)), new(2, At(17, 30))];

    [Fact]
    public void Speakers_match_their_own_speech_events_in_order()
    {
        var assignments = TranscriptAligner.Align(
            [U("u1", "малюська|дл", At(17, 32)), U("u2", "тимошенко|юв", At(17, 40))],
            [new(1, At(17, 32, 5), "малюська|дл", 2), new(2, At(17, 40, 2), "тимошенко|юв", 2)],
            TwoQuestions);

        Assert.All(assignments, a => Assert.Equal((2L, AlignMethod.Direct), (a.QuestionId!.Value, a.Method)));
        Assert.Equal([1, 2], assignments.Select(a => a.EventOrd!.Value));
        Assert.Equal(5, assignments[0].DeltaSeconds);
    }

    [Fact]
    public void Matches_never_cross_in_time()
    {
        var assignments = TranscriptAligner.Align(
            [U("a", "a|aa", At(17, 0)), U("b", "b|bb", At(17, 1))],
            [new(1, At(17, 0, 30), "b|bb", 1), new(2, At(17, 1), "a|aa", 2)],
            TwoQuestions);

        Assert.Equal(1, assignments.Count(a => a.Method == AlignMethod.Direct));
    }

    [Fact]
    public void Speech_split_by_the_chair_shares_one_event()
    {
        var assignments = TranscriptAligner.Align(
            [U("x1", "x|xx", At(17, 0)), U("chair", "голова|гг", At(17, 1)), U("x2", "x|xx", At(17, 2))],
            [new(1, At(17, 0, 5), "x|xx", 1)],
            TwoQuestions);

        Assert.Equal(1, assignments[0].EventOrd);
        Assert.Equal(1, assignments[2].EventOrd);
        Assert.Equal((1L, AlignMethod.Fill), (assignments[1].QuestionId!.Value, assignments[1].Method));
    }

    [Fact]
    public void Unmatched_utterance_between_two_questions_takes_the_visit_running_at_its_time()
    {
        var assignments = TranscriptAligner.Align(
            [U("x", "x|xx", At(17, 20)), U("chair", null, At(17, 31)), U("y", "y|yy", At(17, 35))],
            [new(1, At(17, 20), "x|xx", 1), new(2, At(17, 35), "y|yy", 2)],
            TwoQuestions);

        Assert.Equal((2L, AlignMethod.Fill), (assignments[1].QuestionId!.Value, assignments[1].Method));
    }

    [Fact]
    public void Speech_events_too_far_away_or_of_another_speaker_do_not_match()
    {
        var assignments = TranscriptAligner.Align(
            [U("x", "x|xx", At(17, 0)), U("y", "y|yy", At(17, 40))],
            [new(1, At(17, 10), "x|xx", 1), new(2, At(17, 40), "z|zz", 2)],
            TwoQuestions);

        Assert.All(assignments, a => Assert.Equal(AlignMethod.Fill, a.Method));
    }

    [Fact]
    public void Day_without_chronology_assigns_nothing()
    {
        var assignments = TranscriptAligner.Align([U("x", "x|xx", At(10, 0))], [], []);

        Assert.Equal((null, AlignMethod.None), (assignments[0].QuestionId, assignments[0].Method));
    }
}

public class VoteAnchorsTests
{
    private static readonly DateTime Day = new(2021, 9, 23);

    private static DateTime At(int hour, int minute) => Day.AddHours(hour).AddMinutes(minute);

    [Theory]
    [InlineData("За-275", 275)]
    [InlineData("За – 25", 25)]
    [InlineData("  За—270  Рішення прийнято.", 270)]
    public void Reads_the_chairs_tally(string text, int expected)
    {
        Assert.True(VoteAnchors.TryParseTally(text, out var votesFor));
        Assert.Equal(expected, votesFor);
    }

    [Theory]
    [InlineData("Рішення прийнято.")]
    [InlineData("Зараз голосуємо. За-270")]
    public void Other_paragraphs_are_not_tallies(string text)
    {
        Assert.False(VoteAnchors.TryParseTally(text, out _));
    }

    [Fact]
    public void Runs_of_equal_results_pair_in_order()
    {
        var anchors = VoteAnchors.Anchor(
            [new("p1", 270, At(13, 36)), new("p2", 270, At(13, 38)), new("p3", 270, At(13, 46))],
            [new(15532, 270, At(13, 36)), new(15533, 270, At(13, 38)), new(15536, 271, At(13, 43)), new(15538, 270, At(13, 46))]);

        Assert.Equal([new VoteAnchor(15532, "p1"), new VoteAnchor(15533, "p2"), new VoteAnchor(15538, "p3")], anchors);
    }

    [Fact]
    public void Different_result_or_distant_time_does_not_pair()
    {
        var anchors = VoteAnchors.Anchor(
            [new("p1", 275, At(17, 56)), new("p2", 216, At(19, 0))],
            [new(14273, 274, At(17, 56)), new(14274, 216, At(17, 57))]);

        Assert.Empty(anchors);
    }
}
