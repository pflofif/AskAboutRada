namespace Rada.Web;

/// <summary>A piece of a paragraph, marked when a model's quote covers it.</summary>
public readonly record struct TextPiece(string Text, bool Marked);

/// <summary>Splits a paragraph at the quotes in it, so they can be highlighted without changing a character.</summary>
public static class Marks
{
    /// <param name="spans">Character offsets into <paramref name="text"/>; overlapping or touching spans merge, and spans outside it are cut to it.</param>
    public static IReadOnlyList<TextPiece> Split(string text, IEnumerable<(int Start, int End)> spans)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var (start, end) in spans.Select(s => (Math.Clamp(s.Start, 0, text.Length), Math.Clamp(s.End, 0, text.Length))).Where(s => s.Item1 < s.Item2).Order())
        {
            if (merged.Count > 0 && start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            }
            else
            {
                merged.Add((start, end));
            }
        }

        var pieces = new List<TextPiece>();
        var at = 0;
        foreach (var (start, end) in merged)
        {
            if (start > at)
            {
                pieces.Add(new TextPiece(text[at..start], false));
            }

            pieces.Add(new TextPiece(text[start..end], true));
            at = end;
        }

        if (at < text.Length || pieces.Count == 0)
        {
            pieces.Add(new TextPiece(text[at..], false));
        }

        return pieces;
    }
}
