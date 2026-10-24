using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Rada.Core.ParlaMint;

namespace Rada.Pipeline.Ingest.ParlaMint;

/// <summary>
/// Streams one ParlaMint-UA sitting file: the header, then one body element at a time,
/// so memory does not grow with the size of the sitting.
/// </summary>
public static partial class SittingReader
{
    private static readonly XNamespace Ns = Tei.Ns;

    public static SittingTranscript Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static SittingTranscript Read(Stream stream)
    {
        using var reader = XmlReader.Create(stream, Tei.ReaderSettings);
        reader.MoveToContent();
        var sittingId = reader.GetAttribute("id", XNamespace.Xml.NamespaceName)
            ?? throw new InvalidDataException("The TEI root element has no xml:id.");

        Sitting? sitting = null;
        var body = new BodyBuilder();
        reader.Read();
        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                reader.Read();
                continue;
            }

            switch (reader.LocalName)
            {
                case "teiHeader":
                    sitting = ReadHeader(sittingId, (XElement)XNode.ReadFrom(reader));
                    break;
                case "u":
                    body.AddUtterance((XElement)XNode.ReadFrom(reader));
                    break;
                case "note" or "vocal" or "kinesic" or "incident" or "gap":
                    body.AddBetweenUtterances((XElement)XNode.ReadFrom(reader));
                    break;
                default:
                    reader.Read(); // descend into text / body / div
                    break;
            }
        }

        return new SittingTranscript(
            sitting ?? throw new InvalidDataException($"{sittingId} has no teiHeader."),
            body.Utterances,
            body.Notes);
    }

    private static Sitting ReadHeader(string sittingId, XElement header)
    {
        string? Meeting(string ana) => header.Descendants(Ns + "meeting")
            .FirstOrDefault(m => ((string?)m.Attribute("ana") ?? "").Contains(ana, StringComparison.Ordinal))
            ?.Attribute("n")?.Value;

        var idMatch = SittingIdPattern().Match(sittingId);
        if (!idMatch.Success)
        {
            throw new InvalidDataException($"Unexpected sitting id {sittingId}.");
        }

        var date = Meeting("#parla.sitting") is { } n && DateOnly.TryParseExact(n, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : DateOnly.ParseExact(idMatch.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        var sourceUrl = header.Descendants(Ns + "idno")
            .FirstOrDefault(i => (string?)i.Attribute("subtype") == "parliament")
            ?.Value.Trim();

        return new Sitting(
            sittingId,
            date,
            int.Parse(idMatch.Groups["meeting"].Value, CultureInfo.InvariantCulture),
            ParseInt(Meeting("#parla.term")),
            ParseInt(Meeting("#parla.session")),
            sourceUrl);
    }

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    [GeneratedRegex(@"_(?<date>\d{4}-\d{2}-\d{2})-m(?<meeting>\d+)$")]
    private static partial Regex SittingIdPattern();

    /// <summary>Collects utterances and stage notes in document order, tracking the last time mark.</summary>
    private sealed class BodyBuilder
    {
        private int _ord;
        private DateTime? _lastTime;
        private bool _timeBeforeNextUtterance;

        public List<Utterance> Utterances { get; } = [];

        public List<StageNote> Notes { get; } = [];

        public void AddBetweenUtterances(XElement element)
        {
            var ord = ++_ord;
            if (TryReadTime(element) is { } time)
            {
                _lastTime = time;
                _timeBeforeNextUtterance = true;
                return;
            }

            // The speaker label ("ГОЛОВУЮЧИЙ.", "ІВЧЕНКО В.Є.") repeats u/@who.
            if (element.Name.LocalName == "note" && (string?)element.Attribute("type") == "speaker")
            {
                return;
            }

            Notes.Add(new StageNote(ord, null, null, KindOf(element), Describe(element)));
        }

        public void AddUtterance(XElement u)
        {
            var ord = ++_ord;
            var utteranceId = (string?)u.Attribute(Tei.XmlId)
                ?? throw new InvalidDataException("An utterance has no xml:id.");
            var startedAt = _lastTime;
            var timeExact = _timeBeforeNextUtterance;
            _timeBeforeNextUtterance = false;

            var segments = new List<Segment>();
            foreach (var child in u.Elements())
            {
                if (child.Name.LocalName == "seg")
                {
                    segments.Add(ReadSegment(child, utteranceId, segments.Count + 1));
                }
                else if (TryReadTime(child) is { } time)
                {
                    _lastTime = time;
                }
                else
                {
                    Notes.Add(new StageNote(++_ord, utteranceId, null, KindOf(child), Describe(child)));
                }
            }

            Utterances.Add(new Utterance(
                utteranceId,
                ord,
                Tei.Ref((string?)u.Attribute("who")),
                ParseRole((string?)u.Attribute("ana")),
                startedAt,
                timeExact,
                segments));
        }

        /// <summary>The paragraph without inline stage directions, which become notes of their own.</summary>
        private Segment ReadSegment(XElement seg, string utteranceId, int ord)
        {
            var segmentId = (string?)seg.Attribute(Tei.XmlId)
                ?? throw new InvalidDataException($"A paragraph of {utteranceId} has no xml:id.");
            var startedAt = _lastTime;
            var text = new StringBuilder();
            foreach (var node in seg.Nodes())
            {
                if (node is XText textNode)
                {
                    text.Append(textNode.Value);
                }
                else if (node is XElement inline)
                {
                    if (TryReadTime(inline) is { } time)
                    {
                        _lastTime = time;
                    }
                    else
                    {
                        Notes.Add(new StageNote(++_ord, utteranceId, segmentId, KindOf(inline), Describe(inline)));
                    }

                    text.Append(' ');
                }
            }

            var lang = (string?)seg.Attribute(Tei.XmlLang) ?? "uk";
            return new Segment(segmentId, ord, lang, Tei.CollapseWhitespace(text.ToString()), startedAt);
        }

        private static DateTime? TryReadTime(XElement element) =>
            element.Name.LocalName == "note" && element.Element(Ns + "time")?.Attribute("when")?.Value is { } when
                ? Tei.ParseTime(when)
                : null;

        private static string KindOf(XElement element) =>
            element.Name.LocalName == "note" ? (string?)element.Attribute("type") ?? "note" : element.Name.LocalName;

        private static string Describe(XElement element) =>
            Tei.CollapseWhitespace(element.Element(Ns + "desc")?.Value ?? element.Value);

        private static SpeakerRole ParseRole(string? ana)
        {
            var tokens = (ana ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return tokens.Contains("#chair") ? SpeakerRole.Chair
                : tokens.Contains("#guest") ? SpeakerRole.Guest
                : SpeakerRole.Regular;
        }
    }
}
