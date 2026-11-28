using Microsoft.Extensions.Logging;
using Rada.Core.Debates;
using Rada.Core.Votes;
using Rada.Data.Debates;
using Rada.Pipeline.Review;

namespace Rada.Pipeline.Debates;

/// <summary>
/// <c>debates</c>: per aligned day, the meaning of each vote, debates with their stage, and speeches
/// with their type (docs/en/algorithms.md §4–§6). Votes no rule recognised and bill votes whose stage stayed
/// unknown go to <c>unknown_vote_kinds.csv</c>; speeches tied to an amendment while naming only other
/// amendments go to <c>amendment_mentions.csv</c>.
/// </summary>
public sealed partial class DebatesStage(DebatesStore store, ILogger<DebatesStage> logger)
{
    public async Task<IReadOnlyDictionary<string, object>> RunAsync(DirectoryInfo reviewDirectory, CancellationToken cancellationToken)
    {
        var stats = new Dictionary<string, object>();
        void Count(string key) => stats[key] = (int)stats.GetValueOrDefault(key, 0) + 1;
        var fallbacks = new List<IReadOnlyList<object?>>();
        var mentions = new List<IReadOnlyList<object?>>();
        int debates = 0, speeches = 0, votes = 0;

        var dates = await store.ReadDatesAsync(cancellationToken);
        foreach (var date in dates)
        {
            var input = await store.ReadDayAsync(date, cancellationToken);
            var day = DebateBuilder.BuildDay(date, input.Utterances, input.Votes, input.Questions, input.Reporters, input.PersonNames, input.PassingsByNumber);
            await store.WriteDayAsync(date, day, cancellationToken);

            debates += day.Debates.Count;
            speeches += day.Speeches.Count;
            votes += day.Votes.Count;
            foreach (var debate in day.Debates)
            {
                Count("stage_" + debate.Stage);
            }

            var texts = input.Utterances.SelectMany(u => u.Segments).ToDictionary(s => s.SegmentId, s => s.Text);
            foreach (var speech in day.Speeches)
            {
                Count("speech_" + speech.Type);
                List<int> named = speech.AmendmentNo == 0 ? [] : speech.SegmentIds.SelectMany(id => DebateBuilder.AmendmentNumbers(texts[id])).Distinct().ToList();
                if (named.Count > 0 && !named.Contains(speech.AmendmentNo))
                {
                    mentions.Add([date, speech.SpeechId, speech.QuestionId, speech.AmendmentNo, string.Join(' ', named)]);
                }
            }

            var titles = input.Votes.ToDictionary(v => v.VoteEventId);
            foreach (var vote in day.Votes)
            {
                Count("vote_" + DebatesStore.SnakeCase(vote.Meaning.Kind));
                if (vote.Meaning.RuleId is "title_bill" or "unmatched")
                {
                    var source = titles[vote.VoteEventId];
                    fallbacks.Add([date, vote.VoteEventId, source.QuestionId, vote.Meaning.Kind, source.AnchorSegmentId is not null, source.Title]);
                }
            }
        }

        await ReviewCsv.WriteAsync(reviewDirectory, "unknown_vote_kinds.csv",
            ["date", "vote_event_id", "question_id", "kind", "anchored", "title"], fallbacks, cancellationToken);
        await ReviewCsv.WriteAsync(reviewDirectory, "amendment_mentions.csv",
            ["date", "speech_id", "question_id", "amendment_no", "named_amendments"], mentions, cancellationToken);
        LogBuilt(logger, dates.Count, debates, speeches, votes, fallbacks.Count);

        stats["days"] = dates.Count;
        stats["debates"] = debates;
        stats["speeches"] = speeches;
        stats["votes"] = votes;
        stats["votes_in_fallback_kinds"] = fallbacks.Count;
        stats["amendment_speeches_naming_other_amendments"] = mentions.Count;
        return stats;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Built {Days} days: {Debates} debates, {Speeches} speeches, {Votes} votes classified ({Fallbacks} in fallback kinds, data/review/unknown_vote_kinds.csv)")]
    private static partial void LogBuilt(ILogger logger, int days, int debates, int speeches, int votes, int fallbacks);
}
