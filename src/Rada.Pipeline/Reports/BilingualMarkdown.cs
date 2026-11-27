using System.Text;

namespace Rada.Pipeline.Reports;

/// <summary>A piece of text in English and in Ukrainian. A plain string (a number, a code, data) is the same in both.</summary>
public readonly record struct Bilingual(string En, string Uk)
{
    public static implicit operator Bilingual(string same) => FromString(same);

    public static Bilingual FromString(string same) => new(same, same);
}

/// <summary>
/// A markdown document written in English and Ukrainian at once (AGENTS.md, "Languages"): every line goes to both
/// versions in its own words, while numbers and data are shared, so the two cannot drift apart. Saved as
/// <c>name.md</c> and <c>name.uk.md</c>, each opening with the switch to the other.
/// </summary>
public sealed class BilingualMarkdown
{
    private readonly StringBuilder _english = new();
    private readonly StringBuilder _ukrainian = new();

    public BilingualMarkdown Line(Bilingual text)
    {
        _english.AppendLine(text.En);
        _ukrainian.AppendLine(text.Uk);
        return this;
    }

    public BilingualMarkdown Line(string english, string ukrainian) => Line(new Bilingual(english, ukrainian));

    public BilingualMarkdown Blank() => Line(string.Empty);

    public BilingualMarkdown Table(IReadOnlyList<Bilingual> header, IEnumerable<IReadOnlyList<Bilingual>> rows)
    {
        Line(Row(header));
        Line("|" + string.Concat(header.Select(_ => "---|")));
        foreach (var row in rows)
        {
            Line(Row(row));
        }

        return Blank();
    }

    /// <summary>Writes <paramref name="englishPath"/> and its Ukrainian sibling (<see cref="UkrainianPath"/>).</summary>
    public async Task SaveAsync(string englishPath, CancellationToken cancellationToken)
    {
        var ukrainianPath = UkrainianPath(englishPath);
        var english = $"**English** · [Українська]({Path.GetFileName(ukrainianPath)})\n\n{_english}";
        var ukrainian = $"[English]({Path.GetFileName(englishPath)}) · **Українська**\n\n{_ukrainian}";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(englishPath))!);
        await File.WriteAllTextAsync(englishPath, english.ReplaceLineEndings("\n"), cancellationToken);
        await File.WriteAllTextAsync(ukrainianPath, ukrainian.ReplaceLineEndings("\n"), cancellationToken);
    }

    /// <summary>The Ukrainian version of a document: <c>data-quality.md</c> → <c>data-quality.uk.md</c>.</summary>
    public static string UkrainianPath(string englishPath) => Path.ChangeExtension(englishPath, null) + ".uk.md";

    private static Bilingual Row(IReadOnlyList<Bilingual> cells) =>
        new("| " + string.Join(" | ", cells.Select(c => Cell(c.En))) + " |", "| " + string.Join(" | ", cells.Select(c => Cell(c.Uk))) + " |");

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");
}
