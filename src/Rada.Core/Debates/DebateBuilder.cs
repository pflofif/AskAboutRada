using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Rada.Core.Names;
using Rada.Core.Votes;

namespace Rada.Core.Debates;

public sealed record SegmentText(string SegmentId, string Text);

/// <summary>An utterance of the day in transcript order, with the question <c>align</c> gave it.</summary>
public sealed record DayUtteranceText(string UtteranceId, string? PersonId, string Role, long? QuestionId, IReadOnlyList<SegmentText> Segments);

public sealed record DayVote(int VoteEventId, long QuestionId, string Title, string? AnchorSegmentId, bool? Adopted);

public sealed record QuestionInfo(long QuestionId, string? Number, string? FamilyKey);

/// <param name="AgendaDate">Date of the agenda the reporter is listed in.</param>
public sealed record ReporterInfo(long QuestionId, string? FamilyKey, DateOnly AgendaDate, char Kind, string Name);

public sealed record ClassifiedVote(int VoteEventId, VoteMeaning Meaning, string? TargetNumber);

public sealed record Debate(long QuestionId, DateOnly Date, string? FamilyKey, string? Number, string Stage);

/// <param name="SpeechId">Stable key: question, date, person and amendment (0 when the speech is not about one).</param>
/// <param name="Ord">Position of the first paragraph in the day, for ordering speeches within a debate.</param>
public sealed record Speech(
    string SpeechId,
    long QuestionId,
    DateOnly Date,
    string PersonId,
    int Ord,
    string Type,
    int AmendmentNo,
    IReadOnlyList<string> UtteranceIds,
    IReadOnlyList<string> SegmentIds,
    int Words,
    string TextHash);

public sealed record DebateDay(IReadOnlyList<ClassifiedVote> Votes, IReadOnlyList<Debate> Debates, IReadOnlyList<Speech> Speeches);

/// <summary>
/// Turns one aligned sitting day into debates (question × day), speeches (person × debate ×
/// amendment) with their type, and classified votes (docs/en/algorithms.md §4–§6).
/// </summary>
public static partial class DebateBuilder
{
    public const int ProceduralWordLimit = 25;

    /// <summary>A bill listed this many days before the debate (then postponed) still lends its reporters.</summary>
    public const int ReporterLookbackDays = 14;

    public static DebateDay BuildDay(
        DateOnly date,
        IReadOnlyList<DayUtteranceText> utterances,
        IReadOnlyList<DayVote> votes,
        IReadOnlyDictionary<long, QuestionInfo> questions,
        IReadOnlyList<ReporterInfo> reporters,
        IReadOnlyDictionary<string, IReadOnlyList<string>> personNames,
        IReadOnlyDictionary<string, IReadOnlyList<string>> passingsByNumber)
    {
        var segments = utterances.SelectMany(u => u.Segments).ToList();
        var position = segments.Select((s, i) => (s.SegmentId, i)).ToDictionary(x => x.SegmentId, x => x.i);

        var classified = votes.Select(v =>
        {
            var context = v.AnchorSegmentId is { } anchor && position.TryGetValue(anchor, out var at)
                ? string.Join(' ', segments.Skip(Math.Max(0, at - 3)).Take(Math.Min(at, 3) + 1).Select(s => s.Text))
                : null;
            var meaning = VoteSemantics.Classify(v.Title, context);
            var question = questions.GetValueOrDefault(v.QuestionId);
            var target = meaning.Kind == VoteKind.CancelResolution ? question?.FamilyKey : question?.Number;
            if (meaning.Kind == VoteKind.Adoption && v.Adopted == true && target is not null
                && passingsByNumber.TryGetValue(target, out var passings) && VoteSemantics.FromPassings(passings) is { } fromPassings)
            {
                meaning = fromPassings;
            }

            return new ClassifiedVote(v.VoteEventId, meaning, target);
        }).ToList();

        var kindsByQuestion = votes.Zip(classified).ToLookup(x => x.First.QuestionId, x => x.Second.Meaning.Kind);
        var dayQuestions = utterances
            .Select(u => u.QuestionId)
            .OfType<long>()
            .Concat(votes.Select(v => v.QuestionId))
            .Distinct()
            .ToList();
        var debates = dayQuestions
            .Select(q =>
            {
                var info = questions.GetValueOrDefault(q);
                return new Debate(q, date, info?.FamilyKey, info?.Number, StageOf(kindsByQuestion[q]));
            })
            .ToList();

        // Amendment votes in transcript order; At is null for a vote not anchored in the transcript.
        var amendmentVotes = votes.Zip(classified)
            .Where(x => x.Second.Meaning.Kind == VoteKind.Amendment)
            .Select(x => (x.First.QuestionId, At: x.First.AnchorSegmentId is { } anchor && position.TryGetValue(anchor, out var at) ? at : (int?)null, No: x.Second.Meaning.AmendmentNo!.Value))
            .OrderBy(x => x.At ?? int.MaxValue)
            .ToList();

        var reportersOfDay = reporters
            .Where(r => dayQuestions.Contains(r.QuestionId)
                || (r.AgendaDate <= date && r.AgendaDate >= date.AddDays(-ReporterLookbackDays)))
            .ToList();
        var speeches = BuildSpeeches(date, utterances, position, amendmentVotes, questions, reportersOfDay, personNames);
        return new DebateDay(classified, debates, speeches);
    }

    private static List<Speech> BuildSpeeches(
        DateOnly date,
        IReadOnlyList<DayUtteranceText> utterances,
        Dictionary<string, int> position,
        List<(long QuestionId, int? At, int No)> amendmentVotes,
        IReadOnlyDictionary<long, QuestionInfo> questions,
        IReadOnlyList<ReporterInfo> reporters,
        IReadOnlyDictionary<string, IReadOnlyList<string>> personNames)
    {
        var parts = new List<(string Key, DayUtteranceText Utterance, int AmendmentNo, string ChairBefore)>();
        var chairBefore = "";
        foreach (var u in utterances)
        {
            if (u.Role == "chair")
            {
                chairBefore = string.Join(' ', u.Segments.Select(s => s.Text));
                continue;
            }

            if (u.PersonId is null || u.QuestionId is null || u.Segments.Count == 0)
            {
                continue;
            }

            var amendmentNo = AmendmentOf(u, chairBefore, position, amendmentVotes);
            parts.Add(($"{u.QuestionId}:{date:yyyyMMdd}:{u.PersonId}:{amendmentNo}", u, amendmentNo, chairBefore));
        }

        return [.. parts.GroupBy(p => p.Key).Select(g =>
        {
            var first = g.First();
            var person = first.Utterance.PersonId!;
            var question = first.Utterance.QuestionId!.Value;
            var segmentList = g.SelectMany(p => p.Utterance.Segments).ToList();
            var words = segmentList.Sum(s => s.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
            var type = TypeOf(first.AmendmentNo, ReporterKind(person, question, questions, reporters, personNames), first.ChairBefore, words);
            var text = string.Join('\n', segmentList.Select(s => s.Text));
            return new Speech(
                g.Key, question, date, person, position[segmentList[0].SegmentId], type, first.AmendmentNo,
                [.. g.Select(p => p.Utterance.UtteranceId)], [.. segmentList.Select(s => s.SegmentId)], words,
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
        })];
    }

    /// <summary>
    /// A speech is about an amendment when an amendment vote of the same question follows it and either the chair
    /// has just given the floor on one ("правка номер 3, Івченко") or the speech names the amendment voted next.
    /// The number the chair said wins if a vote on that amendment may still come (after the speech, or not anchored
    /// in the transcript). It may not: the chair announces one result and gives the floor on the next amendment
    /// without the word "правка" ("За-54 Рішення не прийнято. 1464, Василь Іванович"), runs through amendments whose
    /// authors do not insist ("Правка номер 9, Василенко. Не наполягає. 14-а, Умєров"), and a committee reporter
    /// presents the next amendment before the chair names it. Then the speech is about the amendment voted next.
    /// </summary>
    private static int AmendmentOf(DayUtteranceText utterance, string chairBefore, Dictionary<string, int> position, List<(long QuestionId, int? At, int No)> votes)
    {
        var at = position[utterance.Segments[0].SegmentId];
        var next = votes.FirstOrDefault(v => v.QuestionId == utterance.QuestionId && v.At > at);
        if (next == default)
        {
            return 0;
        }

        var pending = votes.Where(v => v.QuestionId == utterance.QuestionId && (v.At is null || v.At > at)).Select(v => v.No).ToHashSet();
        var said = AmendmentNumbers(chairBefore).LastOrDefault(pending.Contains);
        if (said != 0)
        {
            return said;
        }

        return utterance.Segments.Any(s => AmendmentNumbers(s.Text).Contains(next.No)) || AmendmentMention().IsMatch(chairBefore)
            ? next.No
            : 0;
    }

    /// <summary>Amendment numbers a text names after the word "правка" ("правку номер 38", "поправка 2004"), in order.</summary>
    public static IReadOnlyList<int> AmendmentNumbers(string text) =>
        [.. AmendmentMention().Matches(text)
            .Where(m => m.Groups["no"].Success)
            .Select(m => int.Parse(m.Groups["no"].Value, System.Globalization.CultureInfo.InvariantCulture))];

    private static string TypeOf(int amendmentNo, char? reporterKind, string chairBefore, int words)
    {
        var chair = chairBefore.ToLowerInvariant();
        return amendmentNo != 0 ? "amendment"
            : reporterKind == 'D' ? "report"
            : reporterKind == 'S' ? "co_report"
            : chair.Contains("з мотивів", StringComparison.Ordinal) ? "vote_motive"
            : chair.Contains("від фракці", StringComparison.Ordinal) || chair.Contains("від депутатської груп", StringComparison.Ordinal) ? "faction_statement"
            : words < ProceduralWordLimit ? "procedural"
            : "discussion";
    }

    /// <summary>D or S when the person is listed as a reporter of the question or of any question of its bill family.</summary>
    private static char? ReporterKind(
        string personId,
        long questionId,
        IReadOnlyDictionary<long, QuestionInfo> questions,
        IReadOnlyList<ReporterInfo> reporters,
        IReadOnlyDictionary<string, IReadOnlyList<string>> personNames)
    {
        if (!personNames.TryGetValue(personId, out var names))
        {
            return null;
        }

        var family = questions.GetValueOrDefault(questionId)?.FamilyKey;
        var normalized = names.Select(NormalizeName).ToHashSet(StringComparer.Ordinal);
        var match = reporters
            .Where(r => r.QuestionId == questionId || (family is not null && r.FamilyKey == family))
            .Where(r => normalized.Contains(NormalizeName(r.Name)))
            .Select(r => (char?)r.Kind)
            .ToList();
        return match.Contains('D') ? 'D' : match.Contains('S') ? 'S' : null;
    }

    /// <summary>Stage of a debate from its votes; adoption stages outrank procedure.</summary>
    private static string StageOf(IEnumerable<VoteKind> kinds)
    {
        var set = kinds.ToHashSet();
        return set switch
        {
            _ when set.Contains(VoteKind.BasisAndWhole) => "R1W",
            _ when set.Contains(VoteKind.Amendment) || set.Contains(VoteKind.Whole) => "R2",
            _ when set.Contains(VoteKind.Basis) => "R1",
            _ when set.Contains(VoteKind.CancelResolution) => "CANCEL",
            _ when set.Contains(VoteKind.ReturnOrReject) => "REJECT",
            _ when set.Contains(VoteKind.RepeatReading) => "REPEAT",
            _ when set.Contains(VoteKind.Adoption) => "ADOPTION",
            _ => "OTHER",
        };
    }

    private static string NormalizeName(string name) =>
        string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ShortNameKey.NormalizeWord));

    [GeneratedRegex(@"(?:по)?правк\w*(?:\s+(?:номер|№)?\s*(?<no>\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex AmendmentMention();
}
