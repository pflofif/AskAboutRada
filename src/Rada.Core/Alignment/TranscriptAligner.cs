namespace Rada.Core.Alignment;

/// <param name="NameKeys">Short name keys of the speaker valid on the sitting date; empty when the speaker is unknown.</param>
public sealed record AlignUtterance(string UtteranceId, DateTime? StartedAt, IReadOnlySet<string> NameKeys);

public sealed record SpeechEvent(int Ord, DateTime At, string? NameKey, long QuestionId);

/// <summary>A question visit in the chronology: consecutive events of one question; starts at its first event.</summary>
public sealed record QuestionVisit(long QuestionId, DateTime StartedAt);

public enum AlignMethod
{
    /// <summary>Matched to a chronology speech event of the same speaker.</summary>
    Direct,

    /// <summary>Took the question of its neighbours or of the question visit running at its time.</summary>
    Fill,

    /// <summary>No chronology for the day.</summary>
    None,
}

public sealed record UtteranceAssignment(string UtteranceId, long? QuestionId, AlignMethod Method, int? EventOrd, double? DeltaSeconds);

/// <summary>
/// Assigns each transcript utterance of a day to an agenda question (docs/en/algorithms.md §2).
/// <para>
/// Direct matches pair an utterance with a speech event of the same speaker within
/// <see cref="Window"/>; the pairing is monotonic in time (no crossings) and maximises the number of
/// pairs, preferring closer ones. Consecutive utterances of one speaker may share an event: the
/// chronology records one microphone turn where the transcript splits a speech around the chair's
/// remarks. Unmatched utterances take the question shared by the direct matches around them,
/// otherwise the question visit running at their time, otherwise their predecessor's question.
/// </para>
/// </summary>
public static class TranscriptAligner
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(180);

    public static IReadOnlyList<UtteranceAssignment> Align(
        IReadOnlyList<AlignUtterance> utterances,
        IReadOnlyList<SpeechEvent> speechEvents,
        IReadOnlyList<QuestionVisit> visits)
    {
        if (visits.Count == 0)
        {
            return [.. utterances.Select(u => new UtteranceAssignment(u.UtteranceId, null, AlignMethod.None, null, null))];
        }

        var match = MatchMonotonic(utterances, speechEvents);
        var assignments = new UtteranceAssignment[utterances.Count];
        for (var i = 0; i < utterances.Count; i++)
        {
            if (match[i] is { } j)
            {
                var e = speechEvents[j];
                assignments[i] = new UtteranceAssignment(
                    utterances[i].UtteranceId, e.QuestionId, AlignMethod.Direct, e.Ord, (e.At - utterances[i].StartedAt!.Value).TotalSeconds);
            }
        }

        var orderedVisits = visits.OrderBy(v => v.StartedAt).ToList();
        for (var i = 0; i < utterances.Count; i++)
        {
            if (assignments[i] is not null)
            {
                continue;
            }

            var previous = Nearest(assignments, i, -1);
            var next = Nearest(assignments, i, +1);
            long? question = previous is not null && previous.QuestionId == next?.QuestionId
                ? previous.QuestionId
                : VisitAt(orderedVisits, utterances[i].StartedAt) ?? previous?.QuestionId ?? next?.QuestionId;
            assignments[i] = new UtteranceAssignment(
                utterances[i].UtteranceId, question, question is null ? AlignMethod.None : AlignMethod.Fill, null, null);
        }

        return assignments;
    }

    /// <summary>
    /// Monotonic many-to-one matching. F[i, j] is the best score for the first i utterances using
    /// events before j; utterance i-1 may take event j-1 even if utterance i-2 took it as well.
    /// </summary>
    private static int?[] MatchMonotonic(IReadOnlyList<AlignUtterance> utterances, IReadOnlyList<SpeechEvent> events)
    {
        int n = utterances.Count, m = events.Count;
        var f = new double[n + 1, m + 1];
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                f[i, j] = Math.Max(f[i, j - 1], f[i - 1, j] + Math.Max(0, Score(utterances[i - 1], events[j - 1])));
            }
        }

        var match = new int?[n];
        for (int i = n, j = m; i > 0 && j > 0;)
        {
            if (f[i, j] == f[i, j - 1])
            {
                j--;
                continue;
            }

            var score = Score(utterances[i - 1], events[j - 1]);
            if (score > 0 && f[i, j] == f[i - 1, j] + score)
            {
                match[i - 1] = j - 1;
            }

            i--;
        }

        return match;
    }

    /// <summary>1 for a pair plus up to 0.5 for closeness, so the count of pairs comes first; 0 when they cannot pair.</summary>
    private static double Score(AlignUtterance utterance, SpeechEvent speechEvent)
    {
        if (utterance.StartedAt is not { } started || speechEvent.NameKey is null || !utterance.NameKeys.Contains(speechEvent.NameKey))
        {
            return 0;
        }

        var delta = Math.Abs((speechEvent.At - started).TotalSeconds);
        return delta > Window.TotalSeconds ? 0 : 1 + 0.5 * (1 - delta / Window.TotalSeconds);
    }

    private static UtteranceAssignment? Nearest(UtteranceAssignment?[] assignments, int from, int step)
    {
        for (var k = from + step; k >= 0 && k < assignments.Length; k += step)
        {
            if (assignments[k] is { Method: AlignMethod.Direct } direct)
            {
                return direct;
            }
        }

        return null;
    }

    private static long? VisitAt(List<QuestionVisit> visits, DateTime? at) =>
        at is { } time ? visits.LastOrDefault(v => v.StartedAt <= time)?.QuestionId : null;
}
