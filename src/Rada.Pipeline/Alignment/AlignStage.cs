using Microsoft.Extensions.Logging;
using Rada.Core.Alignment;
using Rada.Data.Alignment;
using Rada.Pipeline.Review;

namespace Rada.Pipeline.Alignment;

/// <summary>
/// <c>align</c>: assigns every utterance to an agenda question and anchors roll-call votes in the
/// transcript, one sitting day at a time (docs/en/algorithms.md §2–§3). Deputies' utterances that did not match a
/// speech event directly go to <c>unaligned_utterances.csv</c>.
/// </summary>
public sealed partial class AlignStage(AlignStore store, ILogger<AlignStage> logger)
{
    public async Task<IReadOnlyDictionary<string, object>> RunAsync(DirectoryInfo reviewDirectory, CancellationToken cancellationToken)
    {
        var methodsByRole = new Dictionary<(string Role, AlignMethod Method), int>();
        var deltas = new List<double>();
        var unaligned = new List<IReadOnlyList<object?>>();
        int daysWithChronology = 0, utterancesWithoutChronology = 0, tallies = 0, votes = 0, anchored = 0;

        var dates = await store.ReadSittingDatesAsync(cancellationToken);
        foreach (var date in dates)
        {
            var utterances = await store.ReadUtterancesAsync(date, cancellationToken);
            var chronology = await store.ReadChronologyAsync(date, cancellationToken);
            if (chronology.Count > 0)
            {
                daysWithChronology++;
            }

            var speechEvents = chronology
                .Where(c => c.Kind == "speech")
                .Select(c => new SpeechEvent(c.Ord, c.At, c.ShortKey, c.QuestionId))
                .ToList();
            var assignments = TranscriptAligner.Align([.. utterances.Select(u => u.Utterance)], speechEvents, Visits(chronology));

            var tallyRows = await store.ReadTallyCandidatesAsync(date, cancellationToken);
            var dayTallies = tallyRows
                .Select(t => VoteAnchors.TryParseTally(t.Text, out var votesFor) ? new Tally(t.SegmentId, votesFor, t.StartedAt) : null)
                .OfType<Tally>()
                .ToList();
            var dayVotes = chronology
                .Where(c => c is { Kind: "vote", VoteEventId: not null })
                .Select(c => new VoteMoment(c.VoteEventId!.Value, c.VotesFor, c.At))
                .ToList();
            var anchors = VoteAnchors.Anchor(dayTallies, dayVotes);

            await store.WriteDayAsync(date, assignments, anchors, cancellationToken);

            if (chronology.Count == 0)
            {
                utterancesWithoutChronology += utterances.Count;
                continue;
            }

            tallies += dayTallies.Count;
            votes += dayVotes.Count;
            anchored += anchors.Count;
            for (var i = 0; i < utterances.Count; i++)
            {
                var (utterance, assignment) = (utterances[i], assignments[i]);
                var key = (utterance.Role, assignment.Method);
                methodsByRole[key] = methodsByRole.GetValueOrDefault(key) + 1;
                if (assignment.DeltaSeconds is { } delta)
                {
                    deltas.Add(Math.Abs(delta));
                }

                if (utterance.Role == "regular" && assignment.Method != AlignMethod.Direct)
                {
                    unaligned.Add([date, utterance.Utterance.UtteranceId, utterance.PersonId, utterance.Utterance.StartedAt, assignment.QuestionId, assignment.Method]);
                }
            }
        }

        await ReviewCsv.WriteAsync(reviewDirectory, "unaligned_utterances.csv",
            ["date", "utterance_id", "person_id", "started_at", "assigned_question_id", "method"], unaligned, cancellationToken);

        deltas.Sort();
        var stats = new Dictionary<string, object>
        {
            ["days"] = dates.Count,
            ["days_with_chronology"] = daysWithChronology,
            ["utterances_on_days_without_chronology"] = utterancesWithoutChronology,
            ["delta_seconds_median"] = deltas.Count > 0 ? deltas[deltas.Count / 2] : 0,
            ["delta_seconds_p90"] = deltas.Count > 0 ? deltas[(int)(deltas.Count * 0.9)] : 0,
            ["tallies"] = tallies,
            ["roll_call_votes"] = votes,
            ["votes_anchored"] = anchored,
        };
        foreach (var ((role, method), count) in methodsByRole)
        {
            stats[$"{role}_{method.ToString().ToLowerInvariant()}"] = count;
        }

        var regularTotal = methodsByRole.Where(kv => kv.Key.Role == "regular" && kv.Key.Method != AlignMethod.None).Sum(kv => kv.Value);
        var regularDirect = methodsByRole.GetValueOrDefault(("regular", AlignMethod.Direct));
        LogAligned(logger, daysWithChronology, regularTotal == 0 ? 0 : 100.0 * regularDirect / regularTotal, anchored, tallies);
        return stats;
    }

    /// <summary>Runs of consecutive events of one question; a question can be visited several times a day.</summary>
    private static List<QuestionVisit> Visits(IReadOnlyList<ChronologyRow> chronology)
    {
        var visits = new List<QuestionVisit>();
        foreach (var row in chronology)
        {
            if (visits.Count == 0 || visits[^1].QuestionId != row.QuestionId)
            {
                visits.Add(new QuestionVisit(row.QuestionId, row.At));
            }
        }

        return visits;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Aligned {Days} days with chronology: {DirectShare:F1}% of deputies' utterances matched directly; {Anchored} of {Tallies} tallies anchored to votes")]
    private static partial void LogAligned(ILogger logger, int days, double directShare, int anchored, int tallies);
}
