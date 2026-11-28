using Rada.Core.Analysis;
using Rada.Core.Factions;
using Rada.Core.OpenData;

namespace Rada.Core.Pages;

/// <summary>A bill page with the columns its row is searched and listed by.</summary>
public sealed record BillPageRecord(string FamilyKey, string Title, IReadOnlyList<string> Numbers, DateOnly LastDate, int Debates, int Speeches, BillPage Page);

/// <summary>A deputy page with the columns its row is searched and listed by.</summary>
/// <param name="Names">Every name the person carried, for search.</param>
public sealed record DeputyPageRecord(int RadaId, IReadOnlyList<int> RadaIds, string? PersonId, string FullName, string Names, int Speeches, DeputyPage Page);

/// <summary>
/// Builds bill family pages and deputy pages from rows read set-based (docs/en/api.md; of the LLM fields, the
/// analysis of speeches). Pure: no IO, the same rows give the same pages.
/// </summary>
public sealed class PageBuilder
{
    /// <summary>Length of a speech excerpt, in characters.</summary>
    public const int ExcerptLength = 240;

    private readonly PageProvenance _provenance;
    private readonly ILookup<string, BillRow> _billsByFamily;
    private readonly ILookup<int, PassingRow> _passingsByBill;
    private readonly ILookup<string, DebateRow> _debatesByFamily;
    private readonly Dictionary<(long, DateOnly), DebateRow> _debates;
    private readonly ILookup<(long, DateOnly), SittingRow> _sittings;
    private readonly ILookup<(long, DateOnly), VoteRow> _votes;
    private readonly ILookup<int, TallyRow> _tallies;
    private readonly ILookup<(long, DateOnly), SpeechRow> _speechesByDebate;
    private readonly ILookup<string, SpeechRow> _speechesByPerson;
    private readonly ILookup<string, OwnVoteRow> _ownVotes;
    private readonly Dictionary<string, SpeechAnalysisRow> _analyses;
    private readonly IReadOnlyList<SpeechRow> _speeches;
    private readonly ILookup<string, PersonLinkRow> _linksByPerson;
    private readonly ILookup<int, PersonLinkRow> _linksByRadaId;
    private readonly Dictionary<int, int> _pageIdByRadaId;
    private readonly Dictionary<int, Faction> _factions;
    private readonly FactionTimeline _timeline;
    private readonly Dictionary<string, string> _familyTitles = new(StringComparer.Ordinal);

    public PageBuilder(PageSources sources)
    {
        _provenance = sources.Provenance;
        _billsByFamily = sources.Bills.ToLookup(b => b.FamilyKey, StringComparer.Ordinal);
        _passingsByBill = sources.Passings.ToLookup(p => p.BillId);
        _debatesByFamily = sources.Debates.ToLookup(d => d.FamilyKey, StringComparer.Ordinal);
        _debates = sources.Debates.ToDictionary(d => (d.QuestionId, d.Date));
        _sittings = sources.Sittings.ToLookup(s => (s.QuestionId, s.Date));
        _votes = sources.Votes.ToLookup(v => (v.QuestionId, v.Date));
        _tallies = sources.Tallies.ToLookup(t => t.VoteEventId);
        _speechesByDebate = sources.Speeches.ToLookup(s => (s.QuestionId, s.Date));
        _speechesByPerson = sources.Speeches.ToLookup(s => s.PersonId, StringComparer.Ordinal);
        _ownVotes = sources.OwnVotes.ToLookup(v => v.SpeechId, StringComparer.Ordinal);
        _analyses = sources.Analyses.ToDictionary(a => a.SpeechId, StringComparer.Ordinal);
        _speeches = sources.Speeches;
        _linksByPerson = sources.PersonLinks.ToLookup(l => l.PersonId, StringComparer.Ordinal);
        _linksByRadaId = sources.PersonLinks.ToLookup(l => l.RadaId);
        _factions = sources.Factions.ToDictionary(f => f.Code);
        _timeline = new FactionTimeline(sources.Memberships, sources.Deputies.Select(d => new Mandate(d.RadaId, d.MandateBegin, d.MandateEnd)));

        DeputyGroups = [.. sources.Deputies
            .GroupBy(d => d.PortalId ?? -d.RadaId)
            .Select(g => (IReadOnlyList<DeputyInfo>)[.. g.OrderByDescending(d => d.RadaId)])
            .OrderBy(g => g[0].FullName, StringComparer.Ordinal)];
        _pageIdByRadaId = DeputyGroups.SelectMany(g => g.Select(d => (d.RadaId, PageId: g[0].RadaId))).ToDictionary(x => x.RadaId, x => x.PageId);
    }

    /// <summary>Families with at least one debate: the bill pages.</summary>
    public IReadOnlyList<string> Families => [.. _debatesByFamily.Select(g => g.Key).Order(StringComparer.Ordinal)];

    /// <summary>
    /// One group per person: a deputy who changed surname has two roll-call ids under one profile.
    /// The newest id comes first and keys the page.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<DeputyInfo>> DeputyGroups { get; }

    public BillPageRecord BuildBill(string familyKey)
    {
        var members = _billsByFamily[familyKey]
            .OrderBy(b => b.Number.Length).ThenBy(b => b.Number, StringComparer.Ordinal)
            .ToList();
        var debates = _debatesByFamily[familyKey].OrderBy(d => d.Date).ThenBy(d => d.QuestionId).ToList();
        if (debates.Count == 0)
        {
            throw new ArgumentException($"Family {familyKey} has no debates.", nameof(familyKey));
        }

        var stages = debates.Select(Stage).ToList();
        var speeches = stages.SelectMany(s => s.Speeches).ToList();
        var factionCodes = stages
            .SelectMany(s => s.Votes.SelectMany(v => v.ByFaction.Select(f => f.FactionCode))
                .Concat(s.Speeches.Select(p => p.Speaker.FactionCode)))
            .OfType<int>();

        var page = new BillPage(
            new BillFamily(
                familyKey,
                FamilyTitle(familyKey),
                members.Any(m => m.Number == familyKey) ? familyKey : null,
                [.. members.Select(Card)],
                [.. members.SelectMany(m => _passingsByBill[m.BillId].OrderBy(p => p.Ord).Select(p => new PassingStep(m.Number, p.Date, p.Title)))
                    .OrderBy(p => p.Date)],
                Sources.RadaData),
            stages,
            FactionList(factionCodes),
            new AlignmentCounts(speeches.Count(s => s.Alignment == "direct"), speeches.Count(s => s.Alignment == "fill")),
            _provenance);

        var numbers = members.Select(m => m.Number).Concat(debates.Select(d => d.Number).OfType<string>()).Append(familyKey)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return new BillPageRecord(familyKey, page.Family.Title, numbers, debates[^1].Date, debates.Count, speeches.Count, page);
    }

    public DeputyPageRecord BuildDeputy(IReadOnlyList<DeputyInfo> group, DeputyVotes votes)
    {
        var main = group[0];
        var radaIds = group.Select(d => d.RadaId).ToList();
        var personId = radaIds.SelectMany(id => _linksByRadaId[id]).Select(l => l.PersonId).FirstOrDefault();
        var speeches = personId is null ? [] : _speechesByPerson[personId]
            .Select(s => (Speech: s, Debate: _debates[(s.QuestionId, s.Date)]))
            .OrderByDescending(x => x.Speech.Date).ThenBy(x => x.Speech.Ord)
            .ToList();
        var bills = speeches
            .GroupBy(x => x.Debate.FamilyKey, StringComparer.Ordinal)
            .Select(g => new DeputyBillSpeeches(g.Key, FamilyTitle(g.Key), [.. g.Select(x => new DeputySpeech(
                x.Speech.SpeechId, x.Speech.Date, x.Debate.Number, x.Debate.Stage, x.Speech.SpeechType, AmendmentNo(x.Speech), x.Speech.Words,
                OwnVotes(x.Speech)))]))
            .ToList();

        var history = _timeline.History(radaIds).Select(p => new FactionSpan(p.FactionCode, p.From, p.To, Sources.RadaData)).ToList();
        var names = group.Select(d => d.FullName).Distinct(StringComparer.Ordinal).ToList();
        var page = new DeputyPage(
            main.RadaId,
            radaIds,
            main.FullName,
            [.. names.Skip(1)],
            personId,
            group.Min(d => d.MandateBegin),
            group.Any(d => d.MandateEnd is null) ? null : group.Max(d => d.MandateEnd),
            group.Select(d => d.ProfileUrl).FirstOrDefault(u => u is not null),
            history,
            votes,
            bills,
            FactionList(history.Select(h => h.FactionCode).OfType<int>().Concat(votes.KeyDeviations.Select(d => d.FactionCode))),
            _provenance);

        return new DeputyPageRecord(main.RadaId, radaIds, personId, main.FullName, string.Join("; ", names), speeches.Count, page);
    }

    /// <summary>
    /// The beginning of a paragraph, verbatim, cut at the last space before <paramref name="length"/>
    /// characters and marked with an ellipsis.
    /// </summary>
    public static string Excerpt(string paragraph, int length = ExcerptLength)
    {
        if (paragraph.Length <= length)
        {
            return paragraph;
        }

        var cut = paragraph.LastIndexOf(' ', length);
        return paragraph[..(cut > 0 ? cut : length)].TrimEnd(' ', ',', ';', ':', '–', '—', '-') + "…";
    }

    /// <summary>Type and title of the main bill, of the first member if there is no main one, else the agenda title.</summary>
    private string FamilyTitle(string familyKey)
    {
        if (!_familyTitles.TryGetValue(familyKey, out var title))
        {
            var bills = _billsByFamily[familyKey].ToList();
            var bill = bills.FirstOrDefault(b => b.Number == familyKey)
                ?? bills.OrderBy(b => b.Number.Length).ThenBy(b => b.Number, StringComparer.Ordinal).FirstOrDefault();
            title = bill is not null
                ? $"{bill.Type} {bill.Title}"
                : _debatesByFamily[familyKey].OrderBy(d => d.Date).ThenBy(d => d.QuestionId).First().Title;
            _familyTitles[familyKey] = title;
        }

        return title;
    }

    private static BillCard Card(BillRow b) => new(
        b.Number, b.BillId, b.Role, b.Type, b.Title, b.RegisteredAt, b.Initiator, b.Rubric,
        b.CurrentPhase is null ? null : new BillStatus(b.CurrentPhase, b.CurrentPhaseDate),
        b.SourceUrl,
        Sources.RadaData);

    private StagePage Stage(DebateRow debate)
    {
        var key = (debate.QuestionId, debate.Date);
        return new StagePage(
            debate.QuestionId,
            debate.Date,
            debate.Number,
            debate.Stage,
            debate.Title,
            [.. _sittings[key].OrderBy(s => s.SittingId, StringComparer.Ordinal).Select(s => new SittingLink(s.SittingId, s.SourceUrl, Sources.ParlaMint))],
            [.. _votes[key].OrderBy(v => v.At).ThenBy(v => v.VoteEventId).Select(Vote)],
            [.. _speechesByDebate[key].OrderBy(s => s.Ord).Select(Speech)]);
    }

    private VotePage Vote(VoteRow v) => new(
        v.VoteEventId, v.At, v.Title, v.Kind, v.Polarity, v.AmendmentNo, v.TargetNumber,
        v.For, v.Against, v.Abstain, v.NotVoting, v.Absent, v.Adopted, v.AnchorSegmentId, v.RuleId,
        [.. _tallies[v.VoteEventId]
            .OrderByDescending(t => t.Counts.Present + t.Counts.Absent).ThenBy(t => t.FactionCode ?? int.MaxValue)
            .Select(t => new FactionTally(t.FactionCode, t.Counts.For, t.Counts.Against, t.Counts.Abstain, t.Counts.NotVoting, t.Counts.Absent))],
        Sources.Vote);

    /// <summary>
    /// A speaker as the pages show them: roll-call ids (none for guests), the deputy page and the
    /// faction at the time of the speech.
    /// </summary>
    /// <param name="at">Start of the speech; three speeches have no time in the transcript, and noon of their day still gives that day's faction.</param>
    public static SpeakerRef Speaker(
        string personId, string name, IEnumerable<PersonLinkRow> links, int? deputyPage, FactionTimeline timeline, DateOnly date, DateTime? at)
    {
        var ordered = links.OrderBy(l => l.RadaId).ToList();
        var radaIds = ordered.Select(l => l.RadaId).ToList();
        return new SpeakerRef(
            personId,
            name,
            radaIds,
            radaIds.Count == 0 ? null : deputyPage,
            radaIds.Count == 0 ? null : timeline.FactionAt(radaIds, at ?? date.ToDateTime(new TimeOnly(12, 0))),
            ordered.FirstOrDefault()?.Method,
            Sources.ParlaMint);
    }

    /// <summary>The factions behind <paramref name="codes"/>, by code, with their short labels.</summary>
    public static IReadOnlyList<FactionInfo> FactionList(IEnumerable<int> codes, IReadOnlyDictionary<int, Faction> factions) =>
        [.. codes.Distinct().Order().Where(factions.ContainsKey).Select(c => factions[c])
            .Select(f => new FactionInfo(f.Code, f.Name, FactionNames.ShortName(f.Name), f.Kind.ToString().ToLowerInvariant()))];

    private SpeechPage Speech(SpeechRow s)
    {
        var links = _linksByPerson[s.PersonId].ToList();
        int? deputyPage = links.Count > 0 && _pageIdByRadaId.TryGetValue(links.Min(l => l.RadaId), out var id) ? id : null;
        return new SpeechPage(
            s.SpeechId,
            s.Ord,
            s.At,
            s.SpeechType,
            AmendmentNo(s),
            s.Words,
            s.SegmentIds,
            Excerpt(s.FirstParagraph),
            s.AllDirect ? "direct" : "fill",
            Speaker(s.PersonId, s.PersonName, links, deputyPage, _timeline, s.Date, s.At),
            OwnVotes(s),
            _analyses.TryGetValue(s.SpeechId, out var analysis) ? AnalysisPage(analysis, s.SegmentIds) : null);
    }

    /// <summary>The analysis of every speech that has one, for the speech pages of the API.</summary>
    public IEnumerable<(string SpeechId, SpeechAnalysisPage Page)> SpeechAnalyses() =>
        _speeches.Where(s => _analyses.ContainsKey(s.SpeechId)).Select(s => (s.SpeechId, AnalysisPage(_analyses[s.SpeechId], s.SegmentIds)));

    /// <summary>
    /// The analysis as pages show it: the cited evidence paragraphs become segment ids, and only arguments whose quote
    /// was found in the transcript are listed.
    /// </summary>
    public static SpeechAnalysisPage AnalysisPage(SpeechAnalysisRow row, IReadOnlyList<string> segmentIds)
    {
        var stance = row is { Label: { } label, Target: { } target }
            ? new StancePage(label, target, row.Rationale ?? "", row.AgreementRuns, row.TotalRuns,
                [.. row.Evidence.Select(p => OutputValidator.ParagraphIndex(p, segmentIds.Count)).OfType<int>().Distinct().Select(i => segmentIds[i])])
            : null;
        var arguments = row.Arguments
            .Where(a => a.Verification != "rejected")
            .Select(a => a is { SegmentId: { } segment, Quote: { } quote, CharStart: { } start, CharEnd: { } end }
                ? new ArgumentPage(a.Claim, a.Polarity, segment, quote, start, end, a.Verification)
                : null)
            .OfType<ArgumentPage>()
            .ToList();
        var counts = new QuoteCounts(
            row.Arguments.Count(a => a.Verification == "exact"),
            row.Arguments.Count(a => a.Verification == "snapped"),
            row.Arguments.Count(a => a.Verification == "rejected"));
        return new SpeechAnalysisPage(row.Status, stance, arguments, counts, row.Model, row.PromptVersion, row.AnalyzedAt, Sources.SpeechLlm);
    }

    private List<OwnVote> OwnVotes(SpeechRow s) =>
        [.. _ownVotes[s.SpeechId].OrderBy(v => v.VoteEventId).Select(v => new OwnVote(v.VoteEventId, VoteChoice.Name(v.Choice), Sources.Vote))];

    private static int? AmendmentNo(SpeechRow s) => s.AmendmentNo > 0 ? s.AmendmentNo : null;

    private IReadOnlyList<FactionInfo> FactionList(IEnumerable<int> codes) => FactionList(codes, _factions);
}
