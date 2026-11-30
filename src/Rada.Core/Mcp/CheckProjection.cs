using System.Text.RegularExpressions;
using Rada.Core.Analysis;
using Rada.Core.OpenData;

namespace Rada.Core.Mcp;

/// <summary>
/// check_answer: the quotes and the vote numbers of a draft answer against the transcript and the roll calls
/// (docs/en/plans/plugin.md §5). The model writes the answer; code says whether each quote is verbatim in the paragraph
/// it cites and whether each number is the data's, so that a slip in copying (a row of one vote with the numbers of the
/// next one) is caught before a person reads it. It checks only what it is given.
/// </summary>
public static partial class CheckProjection
{
    public const int MaxQuotes = 25;
    public const int MaxVotes = 30;
    public const int MaxQuoteLength = 1_000;

    /// <summary>The choices a deputy's vote can be checked against, as the tools name them.</summary>
    public static IReadOnlyList<string> Choices { get; } = ["for", "against", "abstain", "not_voting", "absent"];

    /// <param name="speeches">For each cited segment_id, every paragraph of its speech in order; absent when the segment is unknown.</param>
    /// <param name="votes">The votes the claims name, by vote_event_id; absent when unknown.</param>
    public static CheckAnswer Check(
        IReadOnlyList<QuoteClaim> quotes,
        IReadOnlyList<VoteClaim> votes,
        IReadOnlyDictionary<string, IReadOnlyList<ParagraphText>> speeches,
        IReadOnlyDictionary<int, VoteFacts> votesById,
        McpDataInfo data)
    {
        var quoteVerdicts = quotes.Select(q => Quote(q, speeches.GetValueOrDefault(q.SegmentId.Trim()))).ToList();
        var voteVerdicts = votes.Select(v => Vote(v, votesById.GetValueOrDefault(v.VoteEventId))).ToList();
        var problems = quoteVerdicts.Count(q => q.Verdict != "verbatim") + voteVerdicts.Count(v => v.Verdict is not ("match" or "nothing_to_check"));
        var next = problems == 0
            ? "Every quote and number passed here is the data's. Names, dates, numbers and quotes not passed here were not checked."
            : "Fix every item that is not verbatim or match before showing the answer: quote the transcript's words given here (or re-read the paragraph with "
              + "get_speech) and cite segment_id_found where given; take the numbers from result and the choice from choice. Then call check_answer again with the fixed items.";
        return new CheckAnswer(problems == 0, quoteVerdicts.Count + voteVerdicts.Count, problems, quoteVerdicts, voteVerdicts, McpTerms.ResultColumns, next, data.Stamp);
    }

    /// <summary>
    /// Whether the quoted words are the transcript's: every part between ellipses found, in order and on word
    /// boundaries, in the cited paragraph after the normalization quotes are checked with (case, apostrophes, quotation
    /// marks, dashes, «проєкт»). Then in the other paragraphs of the same speech; then the nearest words, if close.
    /// </summary>
    /// <param name="speech">Every paragraph of the speech the cited segment belongs to, in order.</param>
    public static QuoteVerdict Quote(QuoteClaim claim, IReadOnlyList<ParagraphText>? speech)
    {
        var segmentId = claim.SegmentId.Trim();
        if (speech is null || speech.Count == 0)
        {
            return new QuoteVerdict(segmentId, "paragraph_not_found");
        }

        var parts = Parts(claim.Text);
        if (parts.Count == 0)
        {
            return new QuoteVerdict(segmentId, "empty");
        }

        var cited = speech.FirstOrDefault(p => p.SegmentId == segmentId) ?? speech[0];
        var order = speech.OrderBy(p => p != cited).ToList();
        foreach (var paragraph in order)
        {
            if (InOrder(QuoteNormalizer.Normalize(paragraph.Text).Text, parts))
            {
                return paragraph == cited
                    ? new QuoteVerdict(segmentId, "verbatim")
                    : new QuoteVerdict(segmentId, "verbatim_in_another_paragraph", paragraph.SegmentId);
            }
        }

        // Close but not verbatim: the transcript's own words nearest to the quote, found the way the speech analysis
        // checks the model's quotes (a word alignment covering at least 90 % of the quote).
        if (parts.Count == 1)
        {
            foreach (var paragraph in order)
            {
                var single = new SpeechParagraph(paragraph.SegmentId, paragraph.Text, new MaskedText(paragraph.Text, []));
                if (QuoteVerifier.Verify("p1", claim.Text, [single]) is SnappedQuote snapped)
                {
                    return new QuoteVerdict(segmentId, "not_verbatim", paragraph == cited ? null : paragraph.SegmentId, snapped.Quote);
                }
            }
        }

        return new QuoteVerdict(segmentId, "not_verbatim");
    }

    /// <summary>The numbers of one vote, of one faction in it, or one deputy's choice, against the roll call.</summary>
    public static VoteVerdict Vote(VoteClaim claim, VoteFacts? vote)
    {
        if (vote is null)
        {
            return new VoteVerdict(claim.VoteEventId, "vote_not_found");
        }

        if (claim.RadaId is { } radaId)
        {
            if (vote.RollCall.FirstOrDefault(r => r.RadaId == radaId) is not { } entry)
            {
                return new VoteVerdict(claim.VoteEventId, "not_in_roll_call", RadaId: radaId);
            }

            var actual = VoteChoice.Name(entry.Choice);
            return ChoiceKey(claim.Choice) is not { } choice
                ? new VoteVerdict(claim.VoteEventId, "nothing_to_check", RadaId: radaId, Choice: actual)
                : choice == actual
                    ? new VoteVerdict(claim.VoteEventId, "match", RadaId: radaId)
                    : new VoteVerdict(claim.VoteEventId, "mismatch", RadaId: radaId, Wrong: ["choice"], Choice: actual);
        }

        IReadOnlyList<int?> result = vote.Result;
        string? faction = null;
        if (!string.IsNullOrWhiteSpace(claim.Faction))
        {
            var names = vote.Tallies.Select(t => (Tally: t, Name: McpTerms.FactionName(vote.FactionNames, t.FactionCode) ?? McpTerms.NoFaction)).ToList();
            var wanted = NameKey(claim.Faction);
            var found = names.Where(n => NameKey(n.Name) == wanted).ToList() is { Count: 1 } exact
                ? exact
                : names.Where(n => NameKey(n.Name).Contains(wanted, StringComparison.Ordinal) || wanted.Contains(NameKey(n.Name), StringComparison.Ordinal)).ToList();
            if (found.Count != 1)
            {
                return new VoteVerdict(claim.VoteEventId, "faction_not_found", claim.Faction.Trim(), Factions: [.. names.Select(n => n.Name)]);
            }

            faction = found[0].Name;
            result = [.. McpTerms.Result(found[0].Tally).Select(n => (int?)n)];
        }

        int?[] claimed = [claim.For, claim.Against, claim.Abstain, claim.NotVoting, claim.Absent];
        if (claimed.All(n => n is null))
        {
            return new VoteVerdict(claim.VoteEventId, "nothing_to_check", faction, Result: result);
        }

        var wrong = Enumerable.Range(0, claimed.Length).Where(i => claimed[i] is { } n && n != result[i]).Select(i => McpTerms.ResultColumns[i]).ToList();
        return wrong.Count == 0
            ? new VoteVerdict(claim.VoteEventId, "match", faction)
            : new VoteVerdict(claim.VoteEventId, "mismatch", faction, Wrong: wrong, Result: result);
    }

    /// <summary>A choice as the tools name it, from the forms a model may write: "Not voting" → not_voting.</summary>
    public static string? ChoiceKey(string? choice)
    {
        var key = choice?.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        return key is null || key.Length == 0 ? null : key;
    }

    /// <summary>The parts of a quote between ellipses, normalized; empty parts dropped.</summary>
    internal static IReadOnlyList<string> Parts(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. Ellipsis().Split(text).Select(p => QuoteNormalizer.Normalize(p).Text).Where(p => p.Any(char.IsLetterOrDigit))];

    /// <summary>Whether every part occurs in the text, one after another, each starting and ending on a word boundary.</summary>
    internal static bool InOrder(string text, IReadOnlyList<string> parts)
    {
        var from = 0;
        foreach (var part in parts)
        {
            var at = text.IndexOf(part, from, StringComparison.Ordinal);
            while (at >= 0 && !OnWordBoundaries(text, at, at + part.Length))
            {
                at = text.IndexOf(part, at + 1, StringComparison.Ordinal);
            }

            if (at < 0)
            {
                return false;
            }

            from = at + part.Length;
        }

        return true;
    }

    private static bool OnWordBoundaries(string text, int start, int end) =>
        (start == 0 || !IsWordChar(text[start - 1]) || !IsWordChar(text[start]))
        && (end == text.Length || !IsWordChar(text[end]) || !IsWordChar(text[end - 1]));

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '\'';

    /// <summary>A faction name compared without case, quotation marks and extra spaces: «Слуга народу» ≡ слуга народу.</summary>
    private static string NameKey(string name) => QuoteNormalizer.Normalize(name).Text.Replace("\"", "", StringComparison.Ordinal);

    [GeneratedRegex(@"\s*[\[(]?(?:…|\.{3,})[\])]?\s*")]
    private static partial Regex Ellipsis();
}
