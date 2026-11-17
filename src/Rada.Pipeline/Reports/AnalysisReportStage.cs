using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Rada.Analysis;
using Rada.Core.Analysis;
using Rada.Data.Analysis;
using Rada.Data.Reports;
using Rada.Pipeline.Analysis;

namespace Rada.Pipeline.Reports;

/// <summary>
/// <c>analysis-report</c> (design M3 §14): the evaluation report of one analysis configuration, written to
/// <c>eval/reports/&lt;date&gt;-&lt;commit&gt;-&lt;prompt&gt;-&lt;model&gt;-t&lt;temperature&gt;.md</c> — the speeches read,
/// valid output, quote checks with rejected examples, stances and agreement of the runs, the speaker's own vote as a
/// cheap signal, time and tokens, the M3 gates and examples to judge by hand. Built from the database only, no calls.
/// </summary>
public sealed partial class AnalysisReportStage(ReportStore store, AnalysisReviewStore review, TimeProvider time, ILogger<AnalysisReportStage> logger)
{
    /// <summary>M3 gate: invalid output after the repair attempt, of the calls that answered.</summary>
    public const double MaxInvalidShare = 0.01;

    /// <summary>M3 gate: rejected quotes of all arguments of all runs.</summary>
    public const double MaxRejectedShare = 0.05;

    public const int Examples = 10;

    public const int RejectedExamples = 10;

    /// <summary>Characters of a speech shown in an example; the rest is on its page.</summary>
    public const int ExampleLength = 1500;

    private const string Salt = "askaboutrada-m3-report";

    /// <summary>The rows of the configuration: model, prompt and settings are parameters $1–$3 of every query.</summary>
    private static string Of(string alias) => $"{alias}.model = $1 AND {alias}.prompt_hash = $2 AND {alias}.settings_hash = $3";


    public async Task<string> RunAsync(AnalysisConfiguration configuration, DirectoryInfo directory, CancellationToken cancellationToken)
    {
        object?[] key = [configuration.Model, configuration.PromptHash, configuration.SettingsHash];
        var calls = (await store.QueryAsync($"""
            SELECT count(*) FILTER (WHERE status = 'ok' AND attempts = 1), count(*) FILTER (WHERE status = 'ok' AND attempts > 1),
                   count(*) FILTER (WHERE status = 'invalid'), count(*) FILTER (WHERE status = 'error'), coalesce(max(run_no), 0),
                   coalesce(round(avg(tokens_in)), 0), coalesce(round(avg(tokens_out)), 0),
                   coalesce(percentile_disc(0.5) WITHIN GROUP (ORDER BY latency_ms), 0),
                   coalesce(percentile_disc(0.9) WITHIN GROUP (ORDER BY latency_ms), 0),
                   coalesce(sum(latency_ms), 0), coalesce(to_char(min(created_at), 'YYYY-MM-DD'), ''), coalesce(to_char(max(created_at), 'YYYY-MM-DD'), '')
            FROM analysis_runs r WHERE {Of("r")}
            """, cancellationToken, key))[0];
        var (okFirst, okRepaired, invalid, errors, k) = (Long(calls[0]), Long(calls[1]), Long(calls[2]), Long(calls[3]), Long(calls[4]));
        if (okFirst + okRepaired + invalid + errors == 0)
        {
            throw new InvalidOperationException($"No runs of {configuration.Model} with prompt {configuration.PromptVersion} and settings {configuration.Settings}.");
        }

        var prompt = PromptCatalog.Find(configuration.PromptHash);
        var temperature = AnalysisConfigurations.Temperature(configuration).ToString(CultureInfo.InvariantCulture);
        var md = new StringBuilder();
        md.AppendLine(CultureInfo.InvariantCulture, $"# Аналіз промов: {configuration.Model}, промпт {prompt?.Name ?? "?"} ({configuration.PromptVersion}), T = {temperature}, k = {k}").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"> Згенеровано командою `analysis-report` {time.GetUtcNow():yyyy-MM-dd HH:mm} UTC з бази, без викликів моделі. Конвеєр {PipelineInfo.Version}.")
          .AppendLine("> Дизайн і ворота — [docs/plans/m3-speech-analysis.md](../../docs/plans/m3-speech-analysis.md) §14.").AppendLine();

        md.AppendLine("## Конфігурація").AppendLine();
        Table(md, ["Що", "Значення"],
        [
            ["Модель", configuration.Model],
            ["Промпт", $"{prompt?.Name ?? "немає в каталозі"} {configuration.PromptVersion}, хеш `{configuration.PromptHash[..16]}`"],
            ["Налаштування", $"`{configuration.Settings}`"],
            ["Прогонів на промову (k)", k.ToString(CultureInfo.InvariantCulture)],
            ["Позиція", $"більшість прогонів; pro чи con, з якими згодні менше {Percent(StanceTally.MinAgreement)} прогонів, — unclear; промова не про предмет розгляду (target ≠ bill) — unclear"],
            ["Прогони", calls[10] == calls[11] ? calls[10] : $"{calls[10]} … {calls[11]}"],
        ]);

        await ScopeAsync(md, key, cancellationToken);

        md.AppendLine("## Валідність виходу").AppendLine();
        var answered = okFirst + okRepaired + invalid;
        var invalidShare = Share(invalid, answered);
        Table(md, ["Викликів", "Валідні з першої спроби", "Після виправлення", "Невалідні", "Помилки (з'єднання, тайм-аут)", "Невалідних із тих, що відповіли"],
            [[N(okFirst + okRepaired + invalid + errors), N(okFirst), N(okRepaired), N(invalid), N(errors), Percent(invalidShare)]]);

        var quoteRows = await store.QueryAsync($"""
            SELECT a.verification, coalesce(a.reason, ''), coalesce(a.note, ''), count(*)
            FROM arguments a JOIN analysis_runs r USING (run_id) WHERE {Of("r")}
            GROUP BY 1, 2, 3
            """, cancellationToken, key);
        var quotes = quoteRows.Select(r => (Verification: r[0], Reason: r[1], Note: r[2], Count: Long(r[3]))).ToList();
        var argumentCount = quotes.Sum(q => q.Count);
        long Quotes(string verification) => quotes.Where(q => q.Verification == verification).Sum(q => q.Count);
        var rejectedShare = Share(Quotes("rejected"), argumentCount);

        md.AppendLine("## Цитати").AppendLine();
        md.AppendLine("Кожен аргумент кожного прогону: цитата шукається в абзаці, який назвала модель, дослівно після нормалізації (`exact`),")
          .AppendLine("як вирівнювання слів із подібністю ≥ 0,90 (`snapped`) або відхиляється (`rejected`); на сторінках — лише перші два.").AppendLine();
        Table(md, ["Аргументів", "exact", "snapped", "rejected", "Відхилено"],
            [[N(argumentCount), N(Quotes("exact")), N(Quotes("snapped")), N(Quotes("rejected")), Percent(rejectedShare)]]);
        Table(md, ["Причина відхилення", "Цитат"],
            [.. quotes.Where(q => q.Verification == "rejected").GroupBy(q => q.Reason).OrderByDescending(g => g.Sum(q => q.Count))
                .Select(g => (IReadOnlyList<string>)[$"`{g.Key}`", N(g.Sum(q => q.Count))])]);
        Table(md, ["Позначка прийнятої цитати", "Цитат"],
            [.. quotes.Where(q => q.Note.Length > 0).GroupBy(q => q.Note).OrderByDescending(g => g.Sum(q => q.Count))
                .Select(g => (IReadOnlyList<string>)[$"`{g.Key}`", N(g.Sum(q => q.Count))])]);

        var rejected = await store.QueryAsync($"""
            SELECT a.speech_id, a.reason, a.claim, a.quote_model
            FROM arguments a JOIN analysis_runs r USING (run_id)
            WHERE {Of("r")} AND a.verification = 'rejected'
            ORDER BY md5(a.run_id::text || ':' || a.ord || $4) LIMIT {RejectedExamples}
            """, cancellationToken, [.. key, Salt]);
        if (rejected.Count > 0)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"Приклади відхилених цитат (до {RejectedExamples}, вибрані за хешем):").AppendLine();
            Table(md, ["Промова", "Причина", "Твердження", "Цитата моделі"],
                [.. rejected.Select(r => (IReadOnlyList<string>)[$"`{r[0]}`", $"`{r[1]}`", r[2], r[3]])]);
        }

        await StancesAsync(md, key, cancellationToken);
        await OwnVotesAsync(md, key, cancellationToken);

        md.AppendLine("## Час і токени").AppendLine();
        var timed = okFirst + okRepaired + invalid;
        Table(md, ["Викликів із відповіддю", "Токенів на вхід (середнє)", "Токенів на вихід (середнє)", "Секунд на виклик, p50", "p90", "Годин GPU разом", "Вартість"],
            [[N(timed), calls[5], calls[6], Seconds(calls[7]), Seconds(calls[8]),
              (Long(calls[9]) / 3_600_000.0).ToString("0.0", CultureInfo.InvariantCulture), "$0 (локально)"]]);

        md.AppendLine("## Ворота M3").AppendLine();
        Table(md, ["Ворота", "Ціль", "Значення", "Пройдено"],
        [
            ["Невалідний вихід", "≤ " + Percent(MaxInvalidShare), Percent(invalidShare), invalidShare <= MaxInvalidShare ? "✅" : "❌"],
            ["Відхилені цитати", "≤ " + Percent(MaxRejectedShare), Percent(rejectedShare), rejectedShare <= MaxRejectedShare ? "✅" : "❌"],
            ["Ручний перегляд 5599", "без грубих помилок", "CSV з `export-review` у `eval/review/`", "перевіряє людина"],
        ]);

        await ExamplesAsync(md, configuration, cancellationToken);

        var path = Path.Combine(directory.FullName, $"{time.GetUtcNow():yyyy-MM-dd}-{Commit()}-{AnalysisConfigurations.FileStem(configuration)}.md");
        directory.Create();
        await File.WriteAllTextAsync(path, md.ToString().ReplaceLineEndings("\n"), cancellationToken);
        LogWritten(logger, path, invalidShare, rejectedShare);
        return path;
    }

    /// <summary>The families the runs belong to and how many of their speeches were read.</summary>
    private async Task ScopeAsync(StringBuilder md, object?[] key, CancellationToken cancellationToken)
    {
        var rows = await store.QueryAsync($"""
            WITH families AS (
                SELECT DISTINCT d.family_key
                FROM analysis_runs r JOIN speeches s USING (speech_id) JOIN debates d USING (question_id, debate_date)
                WHERE {Of("r")} AND d.family_key IS NOT NULL)
            SELECT d.family_key, left((array_agg(q.title ORDER BY s.debate_date, s.ord))[1], 90),
                   count(*), count(*) FILTER (WHERE s.words > $5), count(st.speech_id),
                   count(*) FILTER (WHERE st.speech_id IS NULL AND s.words <= $5 AND EXISTS (
                       SELECT 1 FROM analysis_runs i WHERE i.speech_id = s.speech_id AND i.text_hash = s.text_hash AND i.status = 'invalid'
                         AND {Of("i")}))
            FROM speeches s
            JOIN debates d USING (question_id, debate_date)
            JOIN agenda_questions q USING (question_id)
            LEFT JOIN (stances st JOIN analysis_runs sr USING (run_id))
                   ON st.speech_id = s.speech_id AND sr.text_hash = s.text_hash
                  AND {Of("st")}
            WHERE d.family_key IN (SELECT family_key FROM families) AND s.speech_type = ANY($4) AND s.words >= $6
            GROUP BY d.family_key
            ORDER BY count(*) DESC, d.family_key
            """, cancellationToken, [.. key, AnalysisScope.SpeechTypes.ToArray(), AnalysisScope.MaxWords, AnalysisScope.MinWords]);

        md.AppendLine("## Промови").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"Змістовні промови сімей законопроєктів, у яких є прогони: типи {string.Join(", ", AnalysisScope.SpeechTypes.Select(t => $"`{t}`"))},")
          .AppendLine(CultureInfo.InvariantCulture, $"не коротші за {AnalysisScope.MinWords} слів; довші за {AnalysisScope.MaxWords} слів моделі не надсилаються. «Ще не прочитано» — прогін зупинено лімітом або промова змінилася після прогону.").AppendLine();
        long[] total = new long[4];
        var table = new List<IReadOnlyList<string>>();
        foreach (var r in rows)
        {
            var (speeches, tooLong, stance, invalid) = (Long(r[2]), Long(r[3]), Long(r[4]), Long(r[5]));
            var unread = speeches - tooLong - stance - invalid;
            table.Add([r[0], r[1], N(speeches), N(tooLong), N(stance), N(invalid), N(unread)]);
            total[0] += speeches;
            total[1] += tooLong;
            total[2] += stance;
            total[3] += invalid;
        }

        table.Add(["**разом**", $"сімей: {rows.Count}", N(total[0]), N(total[1]), N(total[2]), N(total[3]), N(total[0] - total[1] - total[2] - total[3])]);
        Table(md, ["Сім'я", "Назва", "Промов", "Довші за ліміт", "З позицією", "Лише невалідні", "Ще не прочитано"], table);
    }

    private async Task StancesAsync(StringBuilder md, object?[] key, CancellationToken cancellationToken)
    {
        const string Labels = """
            count(*) FILTER (WHERE st.label = 'pro'), count(*) FILTER (WHERE st.label = 'con'), count(*) FILTER (WHERE st.label = 'conditional'),
            count(*) FILTER (WHERE st.label = 'neutral'), count(*) FILTER (WHERE st.label = 'unclear')
            """;
        var ofStances = Of("st");

        md.AppendLine("## Позиції").AppendLine();
        md.AppendLine("Мітка після підрахунку прогонів (вище, «Позиція»); `target` — що назвала більшість прогонів.").AppendLine();
        Table(md, ["Мітка", "bill", "procedure", "other_bill", "Разом"], await store.QueryAsync($"""
            SELECT st.label, count(*) FILTER (WHERE st.target = 'bill'), count(*) FILTER (WHERE st.target = 'procedure'),
                   count(*) FILTER (WHERE st.target = 'other_bill'), count(*)
            FROM stances st WHERE {ofStances}
            GROUP BY st.label ORDER BY array_position(ARRAY['pro', 'con', 'conditional', 'neutral', 'unclear'], st.label)
            """, cancellationToken, key));
        Table(md, ["Прогонів згодні з міткою", "Промов"], await store.QueryAsync($"""
            SELECT st.agreement_runs || ' з ' || st.total_runs, count(*) FROM stances st WHERE {ofStances}
            GROUP BY st.agreement_runs, st.total_runs ORDER BY st.total_runs, st.agreement_runs DESC
            """, cancellationToken, key));
        Table(md, ["Стадія обговорення", "Промов", "pro", "con", "conditional", "neutral", "unclear"], await store.QueryAsync($"""
            SELECT d.stage, count(*), {Labels}
            FROM stances st JOIN speeches s USING (speech_id) JOIN debates d USING (question_id, debate_date)
            WHERE {ofStances} GROUP BY d.stage ORDER BY count(*) DESC, d.stage
            """, cancellationToken, key));
        Table(md, ["Тип промови", "Промов", "pro", "con", "conditional", "neutral", "unclear"], await store.QueryAsync($"""
            SELECT s.speech_type, count(*), {Labels}
            FROM stances st JOIN speeches s USING (speech_id)
            WHERE {ofStances} GROUP BY s.speech_type ORDER BY count(*) DESC, s.speech_type
            """, cancellationToken, key));
        md.AppendLine("Розподілу міток за фракціями тут немає: на кількох сотнях промов це шум, а однаковість помилок для фракцій міряється на еталоні G2 (M4).").AppendLine();
    }

    /// <summary>
    /// A cheap signal without a gold set (design M3 §14): does a pro or con stance match how the speaker voted?
    /// For a speech on an amendment, the vote on that amendment; otherwise the last vote that decides the bill in
    /// the debate. Read two ways: towards what is voted on (for = pro) and towards the bill (a "for" on a vote with
    /// polarity −1, such as returning the bill or cancelling its adoption, is against the bill).
    /// </summary>
    private async Task OwnVotesAsync(StringBuilder md, object?[] key, CancellationToken cancellationToken)
    {
        var rows = await store.QueryAsync($"""
            WITH st AS (
                SELECT st.speech_id, st.label, s.question_id, s.debate_date, s.amendment_no, s.person_id, d.stage
                FROM stances st JOIN speeches s USING (speech_id) JOIN debates d USING (question_id, debate_date)
                WHERE {Of("st")} AND st.label IN ('pro', 'con')),
            own AS (
                SELECT DISTINCT ON (st.speech_id) st.speech_id, st.label, st.stage, st.amendment_no > 0 AS on_amendment, v.polarity, r.choice
                FROM st
                JOIN person_links l ON l.person_id = st.person_id
                JOIN chron_events c ON c.event_date = st.debate_date AND c.kind = 'vote'
                JOIN vote_events v ON v.vote_event_id = c.vote_event_id AND v.question_id = st.question_id
                JOIN vote_records r ON r.vote_event_id = v.vote_event_id AND r.rada_id = l.rada_id
                WHERE CASE WHEN st.amendment_no > 0 THEN v.kind = 'amendment' AND v.amendment_no = st.amendment_no ELSE v.polarity <> 0 END
                ORDER BY st.speech_id, v.at DESC, v.vote_event_id DESC)
            SELECT CASE WHEN on_amendment THEN 'поправка' ELSE stage END,
                   count(*), count(*) FILTER (WHERE choice IN (1, 2)),
                   count(*) FILTER (WHERE choice IN (1, 2) AND (label = 'pro') = (choice = 1)),
                   count(*) FILTER (WHERE choice IN (1, 2) AND (label = 'pro') = ((choice = 1) = (coalesce(polarity, 0) >= 0)))
            FROM own GROUP BY 1 ORDER BY count(*) DESC, 1
            """, cancellationToken, key);

        md.AppendLine("## Позиція і власний голос").AppendLine();
        md.AppendLine("Дешевий сигнал без еталону, не точність: промовець може говорити одне й голосувати інакше, а голос буває за процедурою.")
          .AppendLine("Голос — на поправку, якщо промова про поправку, інакше останнє голосування обговорення, що вирішує долю законопроєкту.")
          .AppendLine("«До предмета голосування»: pro = «за». «До законопроєкту»: «за» повернення чи скасування рішення (полярність −1) — це проти законопроєкту.").AppendLine();
        Table(md, ["Стадія", "pro чи con, промовець голосував", "За чи проти", "Збіг до предмета голосування", "Збіг до законопроєкту"],
            [.. rows.Select(r => (IReadOnlyList<string>)[r[0], r[1], r[2], Ratio(r[3], r[2]), Ratio(r[4], r[2])])]);
    }

    private async Task ExamplesAsync(StringBuilder md, AnalysisConfiguration configuration, CancellationToken cancellationToken)
    {
        var speeches = (await review.ReadAsync(configuration, null, cancellationToken))
            .OrderBy(s => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Salt + s.SpeechId))), StringComparer.Ordinal)
            .Take(Examples)
            .OrderBy(s => s.Date).ThenBy(s => s.SpeechId, StringComparer.Ordinal)
            .ToList();

        md.AppendLine("## Приклади для ручної оцінки").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"{speeches.Count} промов, вибраних за хешем ідентифікатора; текст обрізано до {ExampleLength} символів, повний — на сторінці промови.")
          .AppendLine("Аргументи — репрезентативного прогону, як на сторінці, разом із відхиленими цитатами.").AppendLine();
        var n = 0;
        foreach (var s in speeches)
        {
            n++;
            var amendment = s.AmendmentNo > 0 ? $", поправка {s.AmendmentNo}" : "";
            md.AppendLine(CultureInfo.InvariantCulture, $"### {n}. {s.Number ?? s.FamilyKey}, {s.Stage}, `{s.SpeechType}`{amendment}, {s.Date:yyyy-MM-dd}").AppendLine();
            md.AppendLine(CultureInfo.InvariantCulture, $"`/speeches/{s.SpeechId}` на сайті, {s.Words} слів.").AppendLine();
            md.AppendLine(string.Join("\n>\n", Excerpt(s.Paragraphs).Select(p => "> " + p))).AppendLine();
            if (s.Label is null)
            {
                md.AppendLine("**Невалідний вихід** у кожному прогоні: позиції й аргументів немає.").AppendLine();
                continue;
            }

            md.AppendLine(CultureInfo.InvariantCulture, $"**Позиція:** `{s.Label}`, target `{s.Target}`, згодні {s.AgreementRuns} з {s.TotalRuns} прогонів. {s.Rationale}").AppendLine();
            foreach (var a in s.Arguments)
            {
                md.AppendLine(CultureInfo.InvariantCulture, $"- `{a.Polarity}` {a.Claim} — «{a.Quote ?? a.QuoteModel}» (`{AnalysisReviewStage.Check(a)}`)");
            }

            md.AppendLine();
        }
    }

    /// <summary>Whole paragraphs up to <see cref="ExampleLength"/> characters; the one that crosses it is cut at a word.</summary>
    private static List<string> Excerpt(IReadOnlyList<string> paragraphs)
    {
        var excerpt = new List<string>();
        var left = ExampleLength;
        foreach (var paragraph in paragraphs)
        {
            if (paragraph.Length <= left)
            {
                excerpt.Add(paragraph);
                left -= paragraph.Length;
                continue;
            }

            var cut = paragraph.LastIndexOf(' ', Math.Max(left - 1, 0));
            if (cut > 0)
            {
                excerpt.Add(paragraph[..cut] + " …");
            }
            else if (excerpt.Count > 0)
            {
                excerpt[^1] += " …";
            }

            break;
        }

        return excerpt;
    }

    private static void Table(StringBuilder md, IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        md.AppendLine("| " + string.Join(" | ", header) + " |");
        md.AppendLine("|" + string.Concat(header.Select(_ => "---|")));
        foreach (var row in rows)
        {
            md.AppendLine("| " + string.Join(" | ", row.Select(Cell)) + " |");
        }

        md.AppendLine();
    }

    private static string Cell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");

    /// <summary>The commit of the build, from the informational version (<c>1.0.0+3f2a…</c>).</summary>
    private static string Commit() =>
        PipelineInfo.Version.Split('+') is [_, var commit, ..] && commit.Length >= 7 ? commit[..7] : "dev";

    private static long Long(string value) => long.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static double Share(long part, long whole) => whole == 0 ? 0 : (double)part / whole;

    private static string Percent(double share) => (100 * share).ToString("0.0", CultureInfo.InvariantCulture) + " %";

    private static string Ratio(string part, string whole) =>
        Long(whole) == 0 ? "—" : $"{part} ({Percent(Share(Long(part), Long(whole)))})";

    private static string Seconds(string milliseconds) => (Long(milliseconds) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote {Path}: invalid {Invalid:P1}, quotes rejected {Rejected:P1}")]
    private static partial void LogWritten(ILogger logger, string path, double invalid, double rejected);
}
