using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Rada.Core.Analysis;

/// <summary>A replaced span: [MaskedStart, MaskedEnd) in the masked text stands for [OriginalStart, OriginalEnd).</summary>
public readonly record struct MaskSpan(int MaskedStart, int MaskedEnd, int OriginalStart, int OriginalEnd);

/// <summary>A paragraph as the model sees it, with the way back to the original text.</summary>
public sealed record MaskedText(string Text, IReadOnlyList<MaskSpan> Spans)
{
    /// <summary>The original span behind [start, end) of the masked text; a span cutting into a mask takes all of it.</summary>
    public (int Start, int End) ToOriginal(int start, int end) => (Map(start, isEnd: false), Map(end, isEnd: true));

    private int Map(int position, bool isEnd)
    {
        var shift = 0;
        foreach (var span in Spans)
        {
            if (position < span.MaskedStart || (isEnd && position == span.MaskedStart))
            {
                break;
            }

            if (position < span.MaskedEnd || (isEnd && position == span.MaskedEnd))
            {
                return isEnd ? span.OriginalEnd : span.OriginalStart;
            }

            shift = span.OriginalEnd - span.MaskedEnd;
        }

        return position + shift;
    }
}

/// <summary>A form of a person's name, as in <c>person_names</c>.</summary>
public sealed record PersonNameForm(string Surname, string Forename, string? Patronymic);

/// <summary>
/// Hides who is speaking (design M3 §4), by the same rules for everyone. The speaker's surname in any case form,
/// with the forename, patronymic or initials next to it, becomes [ПРОМОВЕЦЬ]. A faction or group of the convocation
/// becomes [ФРАКЦІЯ] when it is named in quotes, or written as a name (capitalized) right after «фракція», «група»,
/// «партія» («фракція Голос», not «групами голоси»); a name of several words also anywhere it is written as a name
/// («Слуга народу», not «за майбутнє країни»), and so is an abbreviation of at least three of its initials («ОПЗЖ»).
/// Other one-word names («голос», «довіра», «батьківщина») are ordinary words and stay. Other people's names are
/// content and stay.
/// </summary>
public sealed class SpeakerMask
{
    public const string SpeakerTag = "[ПРОМОВЕЦЬ]";
    public const string FactionTag = "[ФРАКЦІЯ]";

    private const string Endings = "аяоеєиіїйуюь";
    // «Опозиційна платформа – За життя», «ПЛАТФОРМА-ЗА ЖИТТЯ», «Партія "За майбутнє"».
    private const string WordSeparator = @"(?:\s*[-–—""«»„“”]\s*|\s+)";

    private static readonly SearchValues<char> Vowels = SearchValues.Create("аеєиіїоуюяАЕЄИІЇОУЮЯ");

    private readonly Regex? _speaker;
    private readonly Regex? _faction;

    private SpeakerMask(Regex? speaker, Regex? faction)
    {
        _speaker = speaker;
        _faction = faction;
    }

    /// <param name="speakerNames">All forms of the speaker's name.</param>
    /// <param name="factionNames">Short names of the factions and groups (<c>FactionNames.ShortName</c>).</param>
    public static SpeakerMask Create(IEnumerable<PersonNameForm> speakerNames, IEnumerable<string> factionNames) =>
        new(SpeakerPattern([.. speakerNames]), FactionPattern([.. factionNames]));

    public MaskedText Mask(string text)
    {
        var found = new List<(int Start, int End, string Tag)>();
        if (_faction is not null)
        {
            found.AddRange(_faction.Matches(text).Select(m => (m.Index, m.Index + m.Length, FactionTag)));
        }

        if (_speaker is not null)
        {
            found.AddRange(_speaker.Matches(text).Select(m => (m.Index, m.Index + m.Length, SpeakerTag)));
        }

        var masked = new StringBuilder(text.Length);
        var spans = new List<MaskSpan>();
        var position = 0;
        foreach (var (start, end, tag) in found.OrderBy(f => f.Start).ThenByDescending(f => f.End))
        {
            if (start < position)
            {
                continue;
            }

            masked.Append(text, position, start - position);
            spans.Add(new MaskSpan(masked.Length, masked.Length + tag.Length, start, end));
            masked.Append(tag);
            position = end;
        }

        masked.Append(text, position, text.Length - position);
        return new MaskedText(masked.ToString(), spans);
    }

    private static Regex? SpeakerPattern(IReadOnlyList<PersonNameForm> names)
    {
        var surnames = Alternatives(names.Select(n => n.Surname), capitalized: true);
        if (surnames is null)
        {
            return null;
        }

        var forenames = Alternatives(names.Select(n => n.Forename), capitalized: true);
        var patronymics = Alternatives(names.Select(n => n.Patronymic).OfType<string>(), capitalized: true);
        var initials = Initials(names);
        var given = forenames is null ? null
            : patronymics is null ? forenames
            : $@"{forenames}(?:\s+{patronymics})?";
        var before = given is null ? $@"(?:{initials}\s*)?" : $@"(?:{given}\s+|{initials}\s*)?";
        var after = given is null ? $@"(?:\s*{initials})?" : $@"(?:\s+{given}|\s*{initials})?";
        return new Regex($@"(?<!\w){before}{surnames}{after}(?!\w)", RegexOptions.CultureInvariant);
    }

    private static string Initials(IReadOnlyList<PersonNameForm> names)
    {
        var letters = names
            .Where(n => n.Forename.Length > 0)
            .Select(n => (n.Forename[..1], n.Patronymic is { Length: > 0 } p ? p[..1] : null))
            .Distinct()
            .ToList();
        if (letters.Count == 0)
        {
            return "(?!)";
        }

        return "(?:" + string.Join('|', letters.Select(l => l.Item2 is null
            ? $@"{Regex.Escape(l.Item1)}\."
            : $@"{Regex.Escape(l.Item1)}\.\s*(?:{Regex.Escape(l.Item2)}\.)?")) + ")";
    }

    private static Regex? FactionPattern(IReadOnlyList<string> factionNames)
    {
        var names = factionNames
            .Select(n => n.Split([' ', '-', '–', '—'], StringSplitOptions.RemoveEmptyEntries))
            .Where(words => words.Length > 0)
            .ToList();
        if (names.Count == 0)
        {
            return null;
        }

        var any = string.Join('|', names.Select(words => NamePattern(words, capitalized: false)));
        var capitalized = string.Join('|', names.Select(words => NamePattern(words, capitalized: true)));
        var parts = new List<string>
        {
            $@"[""«„“”]\s*(?:{any})\s*[""»“”]",
            $@"(?i:(?<=(?<!\w)(?:фракці|груп|парті)\w*\s+))(?:{capitalized})(?!\w)",
        };
        parts.AddRange(names.Where(words => words.Length > 1).Select(words => $@"(?<!\w){NamePattern(words, capitalized: true)}(?!\w)"));
        parts.AddRange(names
            .Select(words => string.Concat(words.Select(w => char.ToUpperInvariant(w[0]))))
            .Where(abbreviation => abbreviation.Length >= 3)
            .Distinct()
            .Select(abbreviation => $@"(?<!\w){Regex.Escape(abbreviation)}(?!\w)"));
        return new Regex(string.Join('|', parts), RegexOptions.CultureInvariant);
    }

    /// <summary>The words of a name in any case form; when capitalized, the first letter must be a capital.</summary>
    private static string NamePattern(string[] words, bool capitalized) =>
        string.Join(WordSeparator, words.Select((w, i) => WordForms(w, capitalized && i == 0)));

    private static string? Alternatives(IEnumerable<string> words, bool capitalized)
    {
        var forms = words.Where(w => w.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase).Select(w => WordForms(w, capitalized)).ToList();
        return forms.Count == 0 ? null : "(?:" + string.Join('|', forms) + ")";
    }

    /// <summary>
    /// A word with its case endings: up to two final vowels, «й» or «ь» are dropped, leaving at least three letters,
    /// and up to four letters may follow («Веніславський» → «Веніславськ-ого»). In a word ending in a consonant,
    /// «і» of the last syllable may also be «о» («Федір» → «Федора», «солідарність» → «солідарності»).
    /// </summary>
    private static string WordForms(string word, bool capitalized)
    {
        var stem = word;
        for (var i = 0; i < 2 && stem.Length > 3 && IsEnding(stem[^1]); i++)
        {
            stem = stem[..^1];
        }

        var stems = new List<string> { stem };
        var lastVowel = stem.AsSpan().LastIndexOfAny(Vowels);
        if ((!IsEnding(word[^1]) || char.ToLowerInvariant(word[^1]) == 'ь') && lastVowel > 0 && char.ToLowerInvariant(stem[lastVowel]) == 'і')
        {
            stems.Add(string.Concat(stem.AsSpan(0, lastVowel), char.IsUpper(stem[lastVowel]) ? "О" : "о", stem.AsSpan(lastVowel + 1)));
        }

        var suffix = word.Length >= 3 ? @"\w{0,4}" : "";
        return "(?:" + string.Join('|', stems.Select(s => Stem(s, capitalized) + suffix)) + ")";
    }

    private static bool IsEnding(char c) => Endings.Contains(char.ToLowerInvariant(c), StringComparison.Ordinal);

    private static string Stem(string stem, bool capitalized) => capitalized
        ? $"{Regex.Escape(stem[..1].ToUpperInvariant())}(?i:{Regex.Escape(stem[1..])})"
        : $"(?i:{Regex.Escape(stem)})";
}
