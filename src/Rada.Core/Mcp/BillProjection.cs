using Rada.Core.Bills;
using Rada.Core.Pages;

namespace Rada.Core.Mcp;

/// <summary>
/// A stored bill page as get_bill and get_debate answer it (docs/en/plans/mcp.md §9.3). Pure: the same page gives the
/// same bytes. The numbers are the page's own, so the answers say what the site shows.
/// </summary>
public static class BillProjection
{
    /// <summary>What every get_bill answer suggests next.</summary>
    public static IReadOnlyList<string> BillNext { get; } =
    [
        "get_debate(question_id) for the speakers and every vote of one debate",
        "get_vote(vote_event_id) for the faction breakdown and who voted against their faction",
    ];

    /// <summary>Why a speaker who is a deputy of the convocation has no faction at the time of a speech.</summary>
    public const string NotADeputy = "not a deputy on the date";

    public static BillHit Hit(BillSearchHit hit) =>
        new(hit.FamilyKey, hit.Title, hit.Numbers.Count, hit.LastDate, hit.Debates, hit.Speeches, hit.Speeches > 0 ? "yes" : "votes only");

    /// <summary>
    /// The overview of a family: the bill, the other members, the register's steps, every debate with its deciding
    /// votes. Within <see cref="McpBudget.MaxBytes"/>: the largest families lose the other members' titles first,
    /// then the oldest register steps, then the debates without a deciding vote.
    /// </summary>
    public static BillAnswer Bill(BillPage page, McpDataInfo data)
    {
        var family = page.Family;
        var main = family.Members.FirstOrDefault(m => m.Number == family.MainNumber);
        var header = new BillHeader(
            family.Key, family.Title, main?.Initiator, main?.RegisteredAt, main?.Rubric, main?.Status?.Title, main?.Status?.Date, main?.CardUrl,
            Sources.RadaData);
        var others = family.Members.Where(m => m != main).ToList();
        var steps = family.Passings.Where(p => p.Number == (family.MainNumber ?? family.Key)).ToList();
        var debates = page.Stages.Select(Summary).ToList();
        var transcripts = page.Stages
            .SelectMany(s => s.Sittings.Where(x => x.SourceUrl is not null).Select(x => new TranscriptLink(s.Date, x.SourceUrl!)))
            .Distinct()
            .OrderBy(t => t.Date).ThenBy(t => t.Url, StringComparer.Ordinal)
            .ToList();
        var later = page.Stages.Count(s => s.Date > data.TranscriptsTo);
        var coverage = data.TranscriptPeriod + (later == 0
            ? "; every debate of this family is inside it."
            : $"; {later} of {page.Stages.Count} debates of this family are later and have votes only.");

        BillAnswer Build(bool memberTitles, int stepsShown, bool everyDebate)
        {
            var familyRows = others.Select(m => (IReadOnlyList<object?>)[m.Number, m.Role, m.Status?.Title, m.Status?.Date,
                !memberTitles ? null : m.Role == "resolution" ? ResolutionTitle(m.Title) : m.Title]).ToList();
            var shownDebates = everyDebate ? debates : [.. debates.Where(d => d.DecidingVotes is not null)];
            return new BillAnswer(
                header,
                new McpTable(["number", "role", "status", "status_date", "title"], familyRows, Sources.RadaData),
                new RegisterSteps(
                    family.MainNumber ?? family.Key,
                    ["date", "step"],
                    [.. steps.Skip(steps.Count - stepsShown).Select(p => (IReadOnlyList<object?>)[p.Date, p.Title])],
                    Sources.RadaData,
                    stepsShown < steps.Count ? steps.Count - stepsShown : null),
                new DebateList(McpTerms.ResultColumns, shownDebates, Sources.ParlaMint + "+" + Sources.Vote,
                    shownDebates.Count < debates.Count ? debates.Count - shownDebates.Count : null),
                transcripts,
                coverage,
                BillNext,
                data.Stamp,
                main is null
                    ? "The bills register of this snapshot has no card for this family's number: the title is the agenda's, and the status and the register's steps are unknown."
                    : null);
        }

        var answer = Build(memberTitles: true, steps.Count, everyDebate: true);
        foreach (var (titles, shown, every) in new[] { (false, steps.Count, true), (false, Math.Min(steps.Count, 20), true), (false, Math.Min(steps.Count, 20), false) })
        {
            if (McpBudget.Bytes(answer, McpJson.Answers.BillAnswer) <= McpBudget.MaxBytes)
            {
                break;
            }

            answer = Build(titles, shown, every);
        }

        return answer;
    }

    /// <summary>
    /// What a resolution is about, verbatim from its title, without the bill's title that it repeats: «про скасування
    /// рішення Верховної Ради України від 23.09.2021 про прийняття у другому читанні та в цілому проекту Закону про …»
    /// → «про скасування рішення Верховної Ради України від 23.09.2021 про прийняття у другому читанні та в цілому …».
    /// </summary>
    public static string ResolutionTitle(string title)
    {
        foreach (var marker in ResolutionCut)
        {
            var at = title.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (at > 0)
            {
                return title[..at] + " …";
            }
        }

        if (title.Length <= 160)
        {
            return title;
        }

        var space = title.LastIndexOf(' ', 160);
        return title[..(space > 0 ? space : 160)] + " …";
    }

    private static readonly string[] ResolutionCut = [" проекту ", " проєкту ", " законопроекту ", " законопроєкту "];

    /// <summary>The debates of a page that match a number, a stage and a date; every one when none is given.</summary>
    public static IReadOnlyList<StagePage> Matching(BillPage page, string? number, string? stage, DateOnly? date)
    {
        var byNumber = number is null ? page.Stages : [.. page.Stages.Where(s => SameNumber(s.Number, number))];
        if (byNumber.Count == 0)
        {
            byNumber = page.Stages;
        }

        return [.. byNumber.Where(s => (stage is null || s.Stage == stage) && (date is null || s.Date == date))];
    }

    /// <summary>The list of debates to choose from when the arguments match several.</summary>
    public static DebateAnswer Choices(IReadOnlyList<StagePage> stages, McpDataInfo data, string note) =>
        new(null, null, null, [.. stages.Select(Summary)], null,
            ["get_debate(question_id) for one of them; with several on the same question, add date"], data.Stamp, note);

    /// <summary>
    /// One debate: the speeches in order with the speaker's faction at the time and own votes, and every vote, the
    /// deciding ones with their faction breakdown. Both lists are paged together within the budget.
    /// </summary>
    /// <param name="speechFrom">The first speech of this page (from the cursor).</param>
    /// <param name="voteFrom">The first vote of this page (from the cursor).</param>
    public static DebateAnswer Debate(BillPage page, StagePage stage, McpDataInfo data, int speechFrom, int voteFrom)
    {
        var factions = McpTerms.FactionNames(page.Factions);
        var speeches = stage.Speeches.Select(s => SpeechRow(s, factions)).ToList();
        var votes = stage.Votes.Select(v => Vote(v, factions, withFactions: v.Polarity is 1 or -1)).ToList();

        int SpeechBytes(SpeechSummary s) => McpBudget.Bytes(s, McpJson.Answers.SpeechSummary);
        int VoteBytes(VoteSummary v) => McpBudget.Bytes(v, McpJson.Answers.VoteSummary);

        // Each list gets half of the budget; what one leaves unused goes to the other.
        speechFrom = Math.Min(speechFrom, speeches.Count);
        voteFrom = Math.Min(voteFrom, votes.Count);
        var half = McpBudget.RowBytes / 2;
        var voteCount = McpBudget.Fit(votes, voteFrom, half, McpBudget.MaxRows, VoteBytes);
        var speechCount = McpBudget.Fit(speeches, speechFrom, half, McpBudget.MaxRows, SpeechBytes);
        if (speechFrom == speeches.Count)
        {
            voteCount = McpBudget.Fit(votes, voteFrom, McpBudget.RowBytes, McpBudget.MaxRowsAlone, VoteBytes);
        }
        else if (voteFrom == votes.Count)
        {
            speechCount = McpBudget.Fit(speeches, speechFrom, McpBudget.RowBytes, McpBudget.MaxRowsAlone, SpeechBytes);
        }
        var left = McpBudget.RowBytes - McpBudget.Used(votes, voteFrom, voteCount, VoteBytes) - McpBudget.Used(speeches, speechFrom, speechCount, SpeechBytes);
        if (left > 0 && speechFrom + speechCount < speeches.Count)
        {
            speechCount = McpBudget.Fit(speeches, speechFrom, half + left, McpBudget.MaxRows, SpeechBytes);
        }
        else if (left > 0 && voteFrom + voteCount < votes.Count)
        {
            voteCount = McpBudget.Fit(votes, voteFrom, half + left, McpBudget.MaxRows, VoteBytes);
        }

        var sitting = stage.Sittings.Count > 0 ? stage.Sittings[0] : null;
        var cursor = McpCursor.Next([speechFrom + speechCount, voteFrom + voteCount], [speeches.Count, votes.Count]);
        return new DebateAnswer(
            new DebateHeader(stage.QuestionId, stage.Date, stage.Number, stage.Stage, McpTerms.StageName(stage.Stage), stage.Title, sitting?.SourceUrl,
                sitting?.SittingId),
            new SpeechList(McpTerms.FactionAtSpeech, speeches.Count, speechFrom, [.. speeches.Skip(speechFrom).Take(speechCount)], Sources.ParlaMint),
            new VoteList(McpTerms.ResultColumns, McpTerms.FactionAtVote, votes.Count, voteFrom, [.. votes.Skip(voteFrom).Take(voteCount)], Sources.Vote),
            null,
            cursor,
            cursor is null
                ? ["get_speech(speech_id) for a speech in full", "get_vote(vote_event_id) for the roll call of a vote"]
                : ["get_debate(question_id, cursor=next_cursor) for the rest", "get_speech(speech_id) for a speech in full", "get_vote(vote_event_id) for the roll call of a vote"],
            data.Stamp,
            stage.Date > data.TranscriptsTo ? $"{data.TranscriptPeriod}: this debate is later, so it has votes only." : null);
    }

    public static DebateSummary Summary(StagePage stage)
    {
        var deciding = stage.Votes.Where(v => v.Polarity is 1 or -1).ToList();
        return new DebateSummary(stage.QuestionId, stage.Date, stage.Number, stage.Stage, McpTerms.StageName(stage.Stage), stage.Speeches.Count,
            stage.Votes.Count, deciding.Count == 0 ? null : [.. deciding.Select(v => Vote(v, factions: null, withFactions: false))]);
    }

    public static VoteSummary Vote(VotePage vote, IReadOnlyDictionary<int, string>? factions, bool withFactions) =>
        new(vote.VoteEventId, vote.At, vote.Kind, McpTerms.ForMeans(vote.Kind, vote.Polarity), McpTerms.Result(vote), vote.Adopted,
            vote.AmendmentNo,
            withFactions && factions is not null && vote.ByFaction.Count > 0
                ? vote.ByFaction.ToDictionary(f => McpTerms.FactionName(factions, f.FactionCode) ?? McpTerms.NoFaction, McpTerms.Result)
                : null);

    public static SpeechSummary SpeechRow(SpeechPage speech, IReadOnlyDictionary<int, string> factions)
    {
        var speaker = speech.Speaker;
        var guest = speaker.RadaIds.Count == 0;
        return new SpeechSummary(
            speech.SpeechId,
            speech.At,
            speaker.Name,
            speaker.DeputyPage,
            McpTerms.FactionName(factions, speaker.FactionCode),
            !guest && speaker.FactionCode is null ? NotADeputy : null,
            guest ? true : null,
            speech.SpeechType,
            speech.AmendmentNo,
            speech.Words,
            speech.Excerpt,
            speech.SegmentIds.Count > 0 ? speech.SegmentIds[0] : null,
            OwnVotes(speech.OwnVotes),
            speech.Alignment == "direct" ? null : speech.Alignment);
    }

    public static IReadOnlyDictionary<string, string>? OwnVotes(IReadOnlyList<OwnVote> votes) =>
        votes.Count == 0 ? null : votes.ToDictionary(v => v.VoteEventId.ToString(System.Globalization.CultureInfo.InvariantCulture), v => v.Choice);

    /// <summary>Whether a debate's number is the one asked for, however it was typed («5599-п3», «5599-P3»).</summary>
    public static bool SameNumber(string? debateNumber, string asked) =>
        debateNumber is not null && (debateNumber == asked || BillQuery.Parse(asked).Number == debateNumber);
}
