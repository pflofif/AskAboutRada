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
/// <c>en/name.md</c> and <c>uk/name.md</c> in sibling language folders, each opening with the switch to the other.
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

    /// <summary>Writes <paramref name="englishPath"/>, which must be under an <c>en</c> folder, and its Ukrainian version (<see cref="UkrainianPath"/>).</summary>
    public async Task SaveAsync(string englishPath, CancellationToken cancellationToken)
    {
        var ukrainianPath = UkrainianPath(englishPath);
        var (_, below) = SplitAtEnglishFolder(englishPath);
        var up = string.Concat(Enumerable.Repeat("../", below.Length));
        var same = string.Join('/', below);
        var english = $"**English** · [Українська]({up}uk/{same})\n\n{_english}";
        var ukrainian = $"[English]({up}en/{same}) · **Українська**\n\n{_ukrainian}";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(englishPath))!);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ukrainianPath))!);
        await File.WriteAllTextAsync(englishPath, english.ReplaceLineEndings("\n"), cancellationToken);
        await File.WriteAllTextAsync(ukrainianPath, ukrainian.ReplaceLineEndings("\n"), cancellationToken);
    }

    /// <summary>
    /// The Ukrainian version of a document has the same path under the sibling <c>uk</c> folder:
    /// <c>docs/en/reports/data-quality.md</c> → <c>docs/uk/reports/data-quality.md</c>.
    /// </summary>
    public static string UkrainianPath(string englishPath)
    {
        var (above, below) = SplitAtEnglishFolder(englishPath);
        return Path.Combine([above, "uk", .. below]);
    }

    /// <summary>Splits a path at its nearest <c>en</c> folder: <c>docs/en/reports/a.md</c> → (<c>docs</c>, [reports, a.md]).</summary>
    private static (string Above, string[] Below) SplitAtEnglishFolder(string englishPath)
    {
        List<string> below = [Path.GetFileName(englishPath)];
        for (var folder = Path.GetDirectoryName(englishPath); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            var name = Path.GetFileName(folder);
            if (name == "en")
            {
                below.Reverse();
                return (Path.GetDirectoryName(folder) ?? string.Empty, [.. below]);
            }

            below.Add(name);
        }

        throw new ArgumentException($"An English document belongs under an 'en' folder: {englishPath}", nameof(englishPath));
    }

    private static Bilingual Row(IReadOnlyList<Bilingual> cells) =>
        new("| " + string.Join(" | ", cells.Select(c => Cell(c.En))) + " |", "| " + string.Join(" | ", cells.Select(c => Cell(c.Uk))) + " |");

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");
}
