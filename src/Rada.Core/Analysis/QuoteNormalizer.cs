using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rada.Core.Analysis;

/// <summary>Normalized text with, for each of its characters, the span of the original it came from.</summary>
public sealed class NormalizedText
{
    private readonly int[] _start;
    private readonly int[] _end;

    internal NormalizedText(string text, int[] start, int[] end)
    {
        Text = text;
        _start = start;
        _end = end;
    }

    public string Text { get; }

    /// <summary>The original span [start, end) behind the normalized span [start, end).</summary>
    public (int Start, int End) ToOriginal(int start, int end) => (_start[start], _end[end - 1]);
}

/// <summary>
/// Normalization for comparing a model's quote with the transcript (docs/en/algorithms.md §8): NFC, lower case, one kind of
/// apostrophe, quote and dash, collapsed spaces, edge punctuation trimmed, «проєкт» ≡ «проект», and Latin
/// look-alikes inside Cyrillic words read as Cyrillic. Every step keeps one character per character, so a
/// match maps back to exact offsets in the original.
/// </summary>
public static partial class QuoteNormalizer
{
    private const string EdgePunctuation = " .,;:!?…-\"'";

    public static NormalizedText Normalize(string text)
    {
        var chars = new StringBuilder(text.Length);
        var start = new List<int>(text.Length);
        var end = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (chars.Length > 0 && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                // A decomposed letter ("і" + U+0308) becomes the composed one, as NFC would write it.
                var composed = string.Concat(chars[^1], c).Normalize(NormalizationForm.FormC);
                if (composed.Length == 1)
                {
                    chars[^1] = composed[0];
                    end[^1] = i + 1;
                    continue;
                }
            }

            c = Fold(char.ToLowerInvariant(c));
            if (char.IsWhiteSpace(c))
            {
                if (chars.Length > 0 && chars[^1] == ' ')
                {
                    end[^1] = i + 1;
                    continue;
                }

                c = ' ';
            }

            chars.Append(c);
            start.Add(i);
            end.Add(i + 1);
        }

        // The transcripts spell "проект" until late 2023; a model may write "проєкт". Same length, same map.
        var folded = chars.Replace("проєкт", "проект").ToString();
        // Latin look-alikes inside Cyrillic words ("частina"), in model output and in transcripts alike; in Cyrillic
        // text a lone Latin "i", "a", "o", "y" or "c" is the conjunction or preposition it looks like.
        var cyrillic = folded.Any(IsCyrillic);
        folded = Word().Replace(folded, m => m.Value.Any(IsCyrillic) || (cyrillic && m.Value is "i" or "a" or "o" or "y" or "c") ? ToCyrillic(m.Value) : m.Value);

        var from = 0;
        while (from < folded.Length && EdgePunctuation.Contains(folded[from], StringComparison.Ordinal))
        {
            from++;
        }

        var to = folded.Length;
        while (to > from && EdgePunctuation.Contains(folded[to - 1], StringComparison.Ordinal))
        {
            to--;
        }

        return new NormalizedText(folded[from..to], [.. start[from..to]], [.. end[from..to]]);
    }

    /// <summary>Words of a normalized text with their spans; apostrophes and hyphens at a word's edges do not count.</summary>
    public static IReadOnlyList<(string Word, int Start, int End)> Words(string normalized) =>
        [.. Word().Matches(normalized)
            .Select(m => (Word: m.Value.Trim('\'', '-'), Start: m.Index, End: m.Index + m.Length))
            .Where(w => w.Word.Length > 0)];

    private static char Fold(char c) => c switch
    {
        '’' or 'ʼ' or '`' or '‘' => '\'',
        '«' or '»' or '„' or '“' or '”' => '"',
        '–' or '—' => '-',
        _ => c,
    };

    private static bool IsCyrillic(char c) => c is >= 'а' and <= 'я' or 'і' or 'ї' or 'є' or 'ґ';

    private static string ToCyrillic(string word) => string.Create(word.Length, word, (span, w) =>
    {
        for (var i = 0; i < w.Length; i++)
        {
            span[i] = w[i] switch
            {
                'a' => 'а',
                'c' => 'с',
                'e' => 'е',
                'i' => 'і',
                'o' => 'о',
                'p' => 'р',
                'x' => 'х',
                'y' => 'у',
                _ => w[i],
            };
        }
    });

    [GeneratedRegex(@"[\w'-]+")]
    private static partial Regex Word();
}
