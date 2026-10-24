using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Rada.Pipeline.Ingest.ParlaMint;

internal static partial class Tei
{
    public static readonly XNamespace Ns = "http://www.tei-c.org/ns/1.0";
    public static readonly XName XmlId = XNamespace.Xml + "id";
    public static readonly XName XmlLang = XNamespace.Xml + "lang";

    public static XmlReaderSettings ReaderSettings { get; } = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        IgnoreComments = true,
    };

    public static XDocument Load(string path)
    {
        using var reader = XmlReader.Create(path, ReaderSettings);
        return XDocument.Load(reader);
    }

    /// <summary>"#fr.sn" → "fr.sn"; several references stay space-separated.</summary>
    public static string? Ref(string? value) => value is null ? null : string.Join(' ', value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(r => r.TrimStart('#')));

    public static string CollapseWhitespace(string text) => Whitespace().Replace(text, " ").Trim();

    public static DateTime ParseTime(string when) =>
        DateTime.ParseExact(when, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
