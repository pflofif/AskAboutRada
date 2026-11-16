using System.Text.RegularExpressions;
using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

/// <summary>
/// The v1 tests (tests/test_evidence_verification_tool.py at v1-prototype) carried over, and the synthetic
/// distortions of design M3 §11 on real paragraphs of the fixtures.
/// </summary>
public partial class QuoteVerifierTests
{
    // The two segments of the v1 tests: 2021-07-01 (the reporter on 5599) and 2021-07-13.
    private const string Reporter = "Вашій увазі з розрахуванням на вашу підтримку пропонується президентський законопроект 5599 щодо олігархів.";
    private const string OtherSession = "Додаткові повноваження і механізми передбачені моїм законопроектом дають таку можливість і дають можливість боротися з олігархічними капіталами.";

    private static SpeechParagraph Plain(string text, int n = 1) => new($"s.p{n}", text, new MaskedText(text, []));

    private static SpeechParagraph[] Speech(params string[] paragraphs) => [.. paragraphs.Select((p, i) => Plain(p, i + 1))];

    // ── v1 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Exact_quote_is_verified_with_its_offsets()
    {
        var check = Assert.IsType<ExactQuote>(QuoteVerifier.Verify("p1", "законопроект 5599 щодо олігархів", Speech(Reporter)));

        Assert.Equal("законопроект 5599 щодо олігархів", check.Quote);
        Assert.Equal(check.Quote, Reporter[check.CharStart..check.CharEnd]);
        Assert.Equal((0, 1.0, (string?)null), (check.Paragraph, check.Similarity, check.Note));
    }

    [Fact]
    public void Same_input_gives_the_same_result()
    {
        var speech = Speech(OtherSession);

        Assert.Equal(QuoteVerifier.Verify("p1", "боротися з олігархічними капіталами", speech), QuoteVerifier.Verify("p1", "боротися з олігархічними капіталами", speech));
    }

    [Fact]
    public void Quote_from_another_speech_is_rejected()
    {
        // The v1 failure: the text is from the 2021-07-13 session, the citation points to 2021-07-01.
        var check = QuoteVerifier.Verify("p1", "боротися з олігархічними капіталами", Speech(Reporter));

        Assert.Equal(new RejectedQuote("not_found"), check);
    }

    [Fact]
    public void Paragraph_the_speech_does_not_have_is_rejected()
    {
        Assert.Equal(new RejectedQuote("no_paragraph"), QuoteVerifier.Verify("p2", "законопроект 5599 щодо олігархів", Speech(Reporter)));
        Assert.Equal(new RejectedQuote("no_paragraph"), QuoteVerifier.Verify("u102.p1", "законопроект 5599 щодо олігархів", Speech(Reporter)));
    }

    [Fact]
    public void Fabricated_quote_is_rejected()
    {
        Assert.Equal(new RejectedQuote("not_found"), QuoteVerifier.Verify("p1", "абсолютно вигадана цитата яку модель придумала", Speech(Reporter)));
    }

    [Fact]
    public void Of_two_quotes_only_the_real_one_passes()
    {
        var speech = Speech(OtherSession);

        var real = QuoteVerifier.Verify("p1", "боротися з олігархічними капіталами", speech);
        var invented = QuoteVerifier.Verify("p1", "цей текст не існує у жодному сегменті взагалі", speech);

        Assert.Equal((QuoteVerification.Exact, QuoteVerification.Rejected), (real.Verification, invented.Verification));
    }

    [Fact]
    public void Speech_without_paragraphs_rejects_every_quote()
    {
        Assert.Equal(new RejectedQuote("no_paragraph"), QuoteVerifier.Verify("p1", "законопроект 5599 щодо олігархів", []));
    }

    [Fact]
    public void Each_kind_of_check_names_its_verification()
    {
        QuoteCheck[] checks = [new ExactQuote(0, "текст цитати", 0, 12, null), new SnappedQuote(0, "текст цитати", 0, 12, 0.92), new RejectedQuote("not_found")];

        Assert.Equal([QuoteVerification.Exact, QuoteVerification.Snapped, QuoteVerification.Rejected], checks.Select(c => c.Verification));
    }

    // ── Limits ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("щодо олігархів", "too_short")]
    [InlineData("пропонується президентський … щодо олігархів", "ellipsis")]
    public void Unusable_quote_is_rejected_with_a_reason(string quote, string reason)
    {
        Assert.Equal(new RejectedQuote(reason), QuoteVerifier.Verify("p1", quote, Speech(Reporter)));
    }

    [Fact]
    public void Long_verbatim_quote_is_cut_at_the_last_sentence_end_within_the_limit()
    {
        var sentence = "Це речення з кількох слів про законопроект і про його мету. ";
        var paragraph = string.Concat(Enumerable.Repeat(sentence, 8)).Trim();

        var check = Assert.IsType<ExactQuote>(QuoteVerifier.Verify("p1", paragraph, Speech(paragraph)));

        Assert.Equal("trimmed", check.Note);
        Assert.True(check.Quote.Length <= QuoteVerifier.MaxLength);
        Assert.EndsWith("мету.", check.Quote, StringComparison.Ordinal);
        Assert.StartsWith(check.Quote, paragraph, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_quote_without_a_sentence_end_is_rejected()
    {
        var paragraph = string.Join(' ', Enumerable.Repeat("слово", 80));

        Assert.Equal(new RejectedQuote("too_long"), QuoteVerifier.Verify("p1", paragraph, Speech(paragraph)));
    }

    [Fact]
    public void Quote_found_verbatim_in_another_paragraph_of_the_speech_is_kept_there()
    {
        var check = Assert.IsType<ExactQuote>(QuoteVerifier.Verify("p1", "боротися з олігархічними капіталами", Speech(Reporter, OtherSession)));

        Assert.Equal(("relocated", 1), (check.Note, check.Paragraph));
    }

    [Fact]
    public void Quote_with_a_masked_faction_returns_the_original_name_and_offsets()
    {
        const string original = "Фракція \"Батьківщина\" за прийняття Закону про боротьбу з олігархією.";
        var mask = SpeakerMask.Create([], ["Батьківщина"]);
        var paragraph = new SpeechParagraph("s.p1", original, mask.Mask(original));

        var check = Assert.IsType<ExactQuote>(QuoteVerifier.Verify("p1", "Фракція [ФРАКЦІЯ] за прийняття Закону", [paragraph]));

        Assert.Equal("Фракція \"Батьківщина\" за прийняття Закону", check.Quote);
        Assert.Equal(check.Quote, original[check.CharStart..check.CharEnd]);
    }

    // ── Synthetic distortions on real paragraphs ─────────────────────────────

    public static TheoryData<string> Distortions => ["apostrophe", "quotes", "dashes", "spaces", "case", "latin", "proiekt"];

    [Theory]
    [MemberData(nameof(Distortions))]
    public void Distortion_a_model_makes_without_changing_words_is_still_exact(string distortion)
    {
        var spans = Spans(words: 12).ToList();
        Assert.True(spans.Count >= 100, $"only {spans.Count} spans");

        foreach (var (paragraph, start, end) in spans)
        {
            var quote = Distort(paragraph[start..end], distortion);
            var check = QuoteVerifier.Verify("p1", quote, Speech(paragraph));

            Assert.True(check is ExactQuote, $"{distortion}: «{quote}» → {check}");
            var exact = (ExactQuote)check;
            // The original words, without the punctuation at the quote's edges.
            Assert.Equal(Words(paragraph[start..end]), Words(exact.Quote));
            Assert.Equal(exact.Quote, paragraph[exact.CharStart..exact.CharEnd]);
        }
    }

    [Fact]
    public void Quote_of_13_words_missing_one_is_snapped_to_the_original_words()
    {
        foreach (var (paragraph, start, end) in Spans(words: 13))
        {
            var tokens = Token().Matches(paragraph[start..end]).Select(m => m.Value).ToList();
            var quote = string.Join(' ', tokens.Where((_, i) => i != 6));

            var check = QuoteVerifier.Verify("p1", quote, Speech(paragraph));

            Assert.True(check is SnappedQuote, $"«{quote}» → {check}");
            var snapped = (SnappedQuote)check;
            Assert.Equal(Words(paragraph[start..end]), Words(snapped.Quote));
            Assert.Equal(snapped.Quote, paragraph[snapped.CharStart..snapped.CharEnd]);
            Assert.InRange(snapped.Similarity, QuoteVerifier.MinSimilarity, 1.0);
        }
    }

    [Fact]
    public void Quote_of_8_words_with_2_changed_is_rejected()
    {
        foreach (var (paragraph, start, end) in Spans(words: 8))
        {
            var tokens = Token().Matches(paragraph[start..end]).Select(m => m.Value).ToList();
            tokens[2] = "щосьзовсіміньше";
            tokens[5] = "якесьслівце";

            Assert.IsType<RejectedQuote>(QuoteVerifier.Verify("p1", string.Join(' ', tokens), Speech(paragraph)));
        }
    }

    [Fact]
    public void Thousand_sentences_of_other_speakers_never_pass_as_the_speakers_words()
    {
        // Every paragraph of one speaker on both days, and sentences of everyone else.
        const string speaker = "ФедірВолодимировичВеніславський.1969";
        var speech = Speech([.. FixtureTranscripts.Utterances.Where(u => u.Who == speaker).SelectMany(u => u.Paragraphs)]);
        var said = string.Join('\n', speech.Select(p => QuoteNormalizer.Normalize(p.Original).Text));
        var sentences = FixtureTranscripts.Utterances
            .Where(u => u.Who != speaker)
            .SelectMany(u => u.Paragraphs)
            .SelectMany(p => SentenceEnd().Split(p))
            .Where(s => QuoteNormalizer.Words(QuoteNormalizer.Normalize(s).Text).Count is >= 6 and <= 40)
            .Where(s => !said.Contains(QuoteNormalizer.Normalize(s).Text, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Take(1000)
            .ToList();
        Assert.Equal(1000, sentences.Count);

        var passed = sentences
            .SelectMany(s => Enumerable.Range(1, speech.Length).Select(n => (s, Check: QuoteVerifier.Verify($"p{n}", s, speech))))
            .Where(x => x.Check is KeptQuote)
            .Select(x => $"{x.s} → {x.Check}")
            .ToList();

        Assert.Empty(passed);
    }

    /// <summary>Spans of exactly <paramref name="words"/> tokens of one word each in real paragraphs, one span per paragraph.</summary>
    private static IEnumerable<(string Paragraph, int Start, int End)> Spans(int words)
    {
        foreach (var paragraph in FixtureTranscripts.Utterances.SelectMany(u => u.Paragraphs).Where(p => p.Length < 2000))
        {
            var tokens = Token().Matches(paragraph).ToList();
            for (var i = 2; i + words <= tokens.Count; i += words)
            {
                var span = tokens.GetRange(i, words);
                if (span.All(t => Words(t.Value).Count == 1))
                {
                    yield return (paragraph, span[0].Index, span[^1].Index + span[^1].Length);
                    break;
                }
            }
        }
    }

    private static List<string> Words(string text) => [.. QuoteNormalizer.Words(QuoteNormalizer.Normalize(text).Text).Select(w => w.Word)];

    private static string Distort(string quote, string distortion) => distortion switch
    {
        "apostrophe" => quote.Replace('\'', '’').Replace('ʼ', '\'').Replace('’', 'ʼ'),
        "quotes" => quote.Replace('"', '«').Replace('«', '“').Replace('»', '”'),
        "dashes" => quote.Replace(" - ", " – ").Replace('–', '—'),
        "spaces" => quote.Replace(" ", "  \n "),
        "case" => quote.ToUpperInvariant(),
        "latin" => quote.Replace('і', 'i').Replace('о', 'o').Replace('а', 'a'),
        "proiekt" => quote.Replace("проект", "проєкт").Replace("Проект", "Проєкт"),
        _ => throw new ArgumentOutOfRangeException(nameof(distortion)),
    };

    [GeneratedRegex(@"\S+")]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceEnd();
}
