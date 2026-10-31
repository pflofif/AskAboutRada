using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Rada.Core.Tests.Analysis;

/// <summary>Real paragraphs from tests/fixtures/parlamint (two plenary days around 5599), read without the pipeline.</summary>
internal static partial class FixtureTranscripts
{
    private static readonly XNamespace Tei = "http://www.tei-c.org/ns/1.0";

    /// <summary>Utterances in transcript order: the speaker (<c>u/@who</c> without '#') and the paragraphs' own text.</summary>
    public static IReadOnlyList<(string Who, IReadOnlyList<string> Paragraphs)> Utterances { get; } = Read();

    private static List<(string Who, IReadOnlyList<string> Paragraphs)> Read()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AskAboutRada.slnx")))
        {
            directory = directory.Parent;
        }

        var root = Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("AskAboutRada.slnx"), "tests", "fixtures", "parlamint", "2021");
        return [.. Directory.GetFiles(root, "*.xml").Order(StringComparer.Ordinal)
            .SelectMany(file => XDocument.Load(file).Descendants(Tei + "u"))
            .Select(u => (
                Who: ((string?)u.Attribute("who") ?? "").TrimStart('#'),
                Paragraphs: (IReadOnlyList<string>)[.. u.Elements(Tei + "seg")
                    // The paragraph's own text: stage directions nested in it are not what was said.
                    .Select(seg => Spaces().Replace(string.Concat(seg.Nodes().OfType<XText>().Select(t => t.Value)), " ").Trim())
                    .Where(text => text.Length > 0)]))
            .Where(u => u.Paragraphs.Count > 0)];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
