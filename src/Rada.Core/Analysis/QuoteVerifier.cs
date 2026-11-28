namespace Rada.Core.Analysis;

public enum QuoteVerification { Exact, Snapped, Rejected }

/// <summary>A paragraph of a speech: the original text (<c>segments.text</c>) and what the model saw.</summary>
public sealed class SpeechParagraph(string segmentId, string original, MaskedText masked)
{
    private NormalizedText? _normalized;
    private IReadOnlyList<(string Word, int Start, int End)>? _words;

    public string SegmentId { get; } = segmentId;

    public string Original { get; } = original;

    public MaskedText Masked { get; } = masked;

    /// <summary>The masked text, normalized for comparing quotes.</summary>
    internal NormalizedText Normalized => _normalized ??= QuoteNormalizer.Normalize(Masked.Text);

    internal IReadOnlyList<(string Word, int Start, int End)> Words => _words ??= QuoteNormalizer.Words(Normalized.Text);
}

/// <summary>
/// What checking a model's quote gave: a <see cref="KeptQuote"/>, exact or snapped, or a <see cref="RejectedQuote"/>.
/// Closed, so a switch that handles these needs no default arm, and a new kind breaks the build until it is handled.
/// </summary>
public closed record QuoteCheck
{
    public QuoteVerification Verification => this switch
    {
        ExactQuote => QuoteVerification.Exact,
        SnappedQuote => QuoteVerification.Snapped,
        RejectedQuote => QuoteVerification.Rejected,
    };
}

/// <summary>A quote that passed: always the verbatim text of the original paragraph (<c>segments.text</c>) at exact offsets.</summary>
/// <param name="Paragraph">Index of the paragraph the quote was found in; it differs from the cited one when relocated.</param>
/// <param name="Similarity">1 for an exact quote; for a snapped one, the matched words over the longer of the quote and the span.</param>
public closed record KeptQuote(int Paragraph, string Quote, int CharStart, int CharEnd, double Similarity) : QuoteCheck;

/// <summary>Found verbatim after normalization.</summary>
/// <param name="Note">trimmed (cut at a sentence end to 300 characters), relocated (found verbatim in another paragraph of the speech), both, or null.</param>
public sealed record ExactQuote(int Paragraph, string Quote, int CharStart, int CharEnd, string? Note)
    : KeptQuote(Paragraph, Quote, CharStart, CharEnd, 1.0);

/// <summary>Snapped to the words of the cited paragraph by the word alignment.</summary>
public sealed record SnappedQuote(int Paragraph, string Quote, int CharStart, int CharEnd, double Similarity)
    : KeptQuote(Paragraph, Quote, CharStart, CharEnd, Similarity);

/// <param name="Reason">not_found | too_short | too_long | empty | ellipsis | no_paragraph.</param>
public sealed record RejectedQuote(string Reason) : QuoteCheck;

/// <summary>
/// Checks that a model's quote is what the speaker said (docs/en/algorithms.md §8, design M3 §11): exact after normalization,
/// or snapped to the transcript by a word-level Smith-Waterman alignment that covers at least 90 % of it.
/// A kept quote is always the original text with exact offsets in <c>segments.text</c>.
/// </summary>
public static class QuoteVerifier
{
    public const int MinWords = 4;
    public const int MaxLength = 300;
    public const double MinSimilarity = 0.90;
    public const double MinLengthRatio = 0.8;
    public const double MaxLengthRatio = 1.25;

    /// <param name="paragraphRef">The paragraph the model cited: p1, p2, …</param>
    public static QuoteCheck Verify(string paragraphRef, string? quote, IReadOnlyList<SpeechParagraph> paragraphs)
    {
        if (OutputValidator.ParagraphIndex(paragraphRef, paragraphs.Count) is not { } cited)
        {
            return new RejectedQuote("no_paragraph");
        }

        if (string.IsNullOrWhiteSpace(quote))
        {
            return new RejectedQuote("empty");
        }

        var normalized = QuoteNormalizer.Normalize(quote);
        var words = QuoteNormalizer.Words(normalized.Text);
        if (words.Count < MinWords)
        {
            return new RejectedQuote("too_short");
        }

        // Verbatim in the cited paragraph or, as the same speaker said it, in another paragraph of the speech.
        foreach (var index in Enumerable.Range(0, paragraphs.Count).OrderBy(i => i != cited))
        {
            var paragraph = paragraphs[index].Normalized;
            var at = paragraph.Text.IndexOf(normalized.Text, StringComparison.Ordinal);
            if (at >= 0)
            {
                return Exact(paragraphs[index], index, paragraph.ToOriginal(at, at + normalized.Text.Length), relocated: index != cited);
            }
        }

        if (quote.Length > MaxLength)
        {
            return new RejectedQuote("too_long");
        }

        var target = paragraphs[cited].Normalized;
        var targetWords = paragraphs[cited].Words;
        var (matches, from, to) = SmithWaterman([.. words.Select(w => w.Word)], [.. targetWords.Select(w => w.Word)]);
        var span = to - from;
        if (span > 0)
        {
            var similarity = (double)matches / Math.Max(words.Count, span);
            var ratio = (double)span / words.Count;
            if (similarity >= MinSimilarity && ratio is >= MinLengthRatio and <= MaxLengthRatio)
            {
                var (start, end) = OriginalSpan(paragraphs[cited], target.ToOriginal(targetWords[from].Start, targetWords[to - 1].End));
                return new SnappedQuote(cited, paragraphs[cited].Original[start..end], start, end, Math.Round(similarity, 3));
            }
        }

        return new RejectedQuote(quote.Contains("...", StringComparison.Ordinal) || quote.Contains('…', StringComparison.Ordinal) ? "ellipsis" : "not_found");
    }

    private static QuoteCheck Exact(SpeechParagraph paragraph, int index, (int Start, int End) masked, bool relocated)
    {
        var (start, end) = OriginalSpan(paragraph, masked);
        var original = paragraph.Original[start..end];
        var note = relocated ? "relocated" : null;
        if (original.Length <= MaxLength)
        {
            return new ExactQuote(index, original, start, end, note);
        }

        // Verbatim but long: keep it verbatim up to the last sentence end within the limit.
        var cut = original.AsSpan(0, MaxLength).LastIndexOfAny(".!?…");
        if (cut > 0 && QuoteNormalizer.Words(QuoteNormalizer.Normalize(original[..(cut + 1)]).Text).Count >= MinWords)
        {
            return new ExactQuote(index, original[..(cut + 1)], start, start + cut + 1, relocated ? "relocated,trimmed" : "trimmed");
        }

        return new RejectedQuote("too_long");
    }

    private static (int Start, int End) OriginalSpan(SpeechParagraph paragraph, (int Start, int End) masked) =>
        paragraph.Masked.ToOriginal(masked.Start, masked.End);

    /// <summary>Best local alignment of two word lists (match +2, substitution −1, gap −1): matched words and the span in <paramref name="paragraph"/>.</summary>
    internal static (int Matches, int Start, int End) SmithWaterman(string[] quote, string[] paragraph)
    {
        var rows = new int[quote.Length + 1, paragraph.Length + 1];
        var (best, bestI, bestJ) = (0, 0, 0);
        for (var i = 1; i <= quote.Length; i++)
        {
            for (var j = 1; j <= paragraph.Length; j++)
            {
                var diagonal = rows[i - 1, j - 1] + (string.Equals(quote[i - 1], paragraph[j - 1], StringComparison.Ordinal) ? 2 : -1);
                var score = Math.Max(Math.Max(0, diagonal), Math.Max(rows[i - 1, j] - 1, rows[i, j - 1] - 1));
                rows[i, j] = score;
                if (score > best)
                {
                    (best, bestI, bestJ) = (score, i, j);
                }
            }
        }

        if (best == 0)
        {
            return (0, 0, 0);
        }

        var (row, column, matches, end) = (bestI, bestJ, 0, bestJ);
        while (row > 0 && column > 0 && rows[row, column] > 0)
        {
            if (string.Equals(quote[row - 1], paragraph[column - 1], StringComparison.Ordinal) && rows[row, column] == rows[row - 1, column - 1] + 2)
            {
                matches++;
                (row, column) = (row - 1, column - 1);
            }
            else if (rows[row, column] == rows[row - 1, column] - 1)
            {
                row--;
            }
            else if (rows[row, column] == rows[row, column - 1] - 1)
            {
                column--;
            }
            else
            {
                (row, column) = (row - 1, column - 1);
            }
        }

        return (matches, column, end);
    }
}
