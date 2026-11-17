using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Rada.Data.Reports;

namespace Rada.Pipeline.Reports;

/// <summary>
/// <c>report</c>: a markdown data-quality report built from the database and the last run of each
/// stage. It is committed (docs/reports/data-quality.md), so the history of every number is in git.
/// </summary>
public sealed partial class QualityReportStage(ReportStore store, TimeProvider time, ILogger<QualityReportStage> logger)
{
    /// <summary>The period both sources cover: IX convocation chronology and the local ParlaMint copy.</summary>
    private const string Overlap = "s.sitting_date BETWEEN '2019-08-29' AND (SELECT max(event_date) FROM chron_events)";

    public async Task<string> RunAsync(FileInfo output, DirectoryInfo reviewDirectory, CancellationToken cancellationToken)
    {
        var md = new StringBuilder();
        md.AppendLine("# Якість даних").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"> Згенеровано командою `report` {time.GetUtcNow():yyyy-MM-dd HH:mm} UTC. Конвеєр {PipelineInfo.Version}.").AppendLine();

        md.AppendLine("## Джерела").AppendLine();
        await TableAsync(md, ["Джерело", "Версія знімка", "Отримано"], """
            SELECT source, version, to_char(fetched_at, 'YYYY-MM-DD') FROM source_snapshots ORDER BY source, fetched_at
            """, cancellationToken);

        md.AppendLine("## Корпус").AppendLine();
        await TableAsync(md, ["Що", "Кількість"], """
            SELECT 'засідання', count(*)::text FROM sittings
            UNION ALL SELECT 'репліки', count(*)::text FROM utterances
            UNION ALL SELECT 'абзаци', count(*)::text FROM segments
            UNION ALL SELECT 'ремарки', count(*)::text FROM stage_notes
            UNION ALL SELECT 'особи', count(*)::text FROM persons
            UNION ALL SELECT 'ID голосування', count(*)::text FROM deputies
            UNION ALL SELECT 'питання порядку денного', count(*)::text FROM agenda_questions
            UNION ALL SELECT 'дні хронології', count(DISTINCT event_date)::text FROM chron_events
            UNION ALL SELECT 'голосування', count(*)::text FROM vote_events WHERE kind IS DISTINCT FROM 'registration'
            UNION ALL SELECT 'поіменні голоси', count(*)::text FROM vote_records
            UNION ALL SELECT 'законопроєкти', count(*)::text FROM bills
            """, cancellationToken);

        md.AppendLine("## Зіставлення осіб").AppendLine();
        await TableAsync(md, ["Показник", "Значення"], StatsSql("link-persons"), cancellationToken);

        md.AppendLine("## Фракції").AppendLine();
        md.AppendLine("Фракцію на момент голосування чи виступу дають заяви депутатів про перехід (`mps-trans_fr.csv`).")
          .AppendLine("Код фракції в поіменних результатах — це склад на день, коли портал згенерував файл хронології, а більшість файлів перегенеровано у 2024–2026 роках.")
          .AppendLine("Тому для розкладу голосів за фракціями код із поіменних результатів не використовується.").AppendLine();
        await TableAsync(md, ["Показник", "Значення"], """
            SELECT 'членств у фракціях і групах', count(*)::text FROM faction_memberships
            UNION ALL SELECT 'ID голосування з членствами', count(DISTINCT rada_id)::text FROM faction_memberships
            UNION ALL SELECT 'змін членства після першого дня скликання', count(*)::text FROM faction_memberships
                      WHERE from_at::date > (SELECT min(from_at)::date FROM faction_memberships)
            """, cancellationToken);
        await TableAsync(md, ["Період", "Поіменних голосів", "Код фракції ≠ фракція на момент голосування", "Частка"], """
            SELECT CASE WHEN v.at::date <= (SELECT max(sitting_date) FROM sittings) THEN 'зі стенограмою' ELSE 'після стенограм' END,
                   count(*),
                   count(*) FILTER (WHERE m.faction_code IS DISTINCT FROM r.faction_code),
                   round(100.0 * count(*) FILTER (WHERE m.faction_code IS DISTINCT FROM r.faction_code) / nullif(count(*), 0), 1) || ' %'
            FROM vote_records r
            JOIN vote_events v USING (vote_event_id)
            LEFT JOIN faction_memberships m ON m.rada_id = r.rada_id AND v.at >= m.from_at AND (m.to_at IS NULL OR v.at < m.to_at)
            GROUP BY 1 ORDER BY 1 DESC
            """, cancellationToken);

        md.AppendLine("## Вирівнювання стенограм з хронологією").AppendLine();
        md.AppendLine("Спільний період: 2019-08-29 … останній день хронології, що є в ParlaMint.").AppendLine();
        await TableAsync(md, ["Роль", "direct", "fill", "none", "Частка direct"], $"""
            SELECT u.role,
                   count(*) FILTER (WHERE align_method = 'direct'),
                   count(*) FILTER (WHERE align_method = 'fill'),
                   count(*) FILTER (WHERE align_method = 'none' OR align_method IS NULL),
                   round(100.0 * count(*) FILTER (WHERE align_method = 'direct') / nullif(count(*), 0), 1) || ' %'
            FROM utterances u JOIN sittings s USING (sitting_id)
            WHERE {Overlap}
            GROUP BY u.role ORDER BY u.role
            """, cancellationToken);
        await TableAsync(md, ["Показник", "Значення"], StatsSql("align"), cancellationToken);

        md.AppendLine("## Голосування за типами").AppendLine();
        await TableAsync(md, ["Тип", "Полярність", "Кількість", "Із якорем у стенограмі"], """
            SELECT coalesce(kind, '(не класифіковано)'), coalesce(polarity::text, ''), count(*), count(anchor_segment_id)
            FROM vote_events GROUP BY kind, polarity ORDER BY count(*) DESC
            """, cancellationToken);

        md.AppendLine("Голосування, які правила не впізнали (`unmatched`), і голосування за законопроєкт без відомої стадії (`title_bill`).")
          .AppendLine("Стадію називає назва голосування після номера («(№5599) - за основу»); якщо її там немає — фраза головуючого перед результатом, а для прийнятих — етапи проходження того дня.").AppendLine();
        await TableAsync(md, ["Період", "Голосувань", "Не впізнано", "Стадія невідома", "Частка"], """
            SELECT CASE WHEN v.at::date <= (SELECT max(sitting_date) FROM sittings) THEN 'зі стенограмою' ELSE 'після стенограм' END,
                   count(*) FILTER (WHERE kind <> 'registration'),
                   count(*) FILTER (WHERE rule_id = 'unmatched'),
                   count(*) FILTER (WHERE rule_id = 'title_bill'),
                   round(100.0 * count(*) FILTER (WHERE rule_id IN ('unmatched', 'title_bill'))
                         / nullif(count(*) FILTER (WHERE kind <> 'registration'), 0), 1) || ' %'
            FROM vote_events v GROUP BY 1 ORDER BY 1 DESC
            """, cancellationToken);

        md.AppendLine("## Обговорення і промови").AppendLine();
        await TableAsync(md, ["Стадія обговорення", "Кількість"], "SELECT stage, count(*) FROM debates GROUP BY stage ORDER BY count(*) DESC", cancellationToken);
        await TableAsync(md, ["Тип промови", "Кількість", "Медіана слів"], """
            SELECT speech_type, count(*), percentile_disc(0.5) WITHIN GROUP (ORDER BY words)
            FROM speeches GROUP BY speech_type ORDER BY count(*) DESC
            """, cancellationToken);
        await TableAsync(md, ["Показник", "Значення"], """
            SELECT 'промови депутатів (є ID голосування)', count(*)::text FROM speeches s WHERE EXISTS (SELECT 1 FROM person_links l WHERE l.person_id = s.person_id)
            UNION ALL SELECT 'промови в обговореннях законопроєктів', count(*)::text FROM speeches WHERE question_id IN (SELECT question_id FROM debates WHERE family_key IS NOT NULL)
            UNION ALL SELECT 'змістовні промови для аналізу (не процедурні, у законопроєктах)', count(*)::text FROM speeches
                      WHERE speech_type <> 'procedural' AND question_id IN (SELECT question_id FROM debates WHERE family_key IS NOT NULL)
            """, cancellationToken);

        md.AppendLine("## Аналіз промов").AppendLine();
        md.AppendLine("Виклики моделі за конфігураціями (модель, промпт, налаштування); k — прогонів на промову.")
          .AppendLine("Звіт про кожну конфігурацію пише `analysis-report` у [`eval/reports/`](../../eval/reports/).").AppendLine();
        await TableAsync(md, ["Модель", "Промпт", "T", "k", "Викликів", "Валідні з першої спроби", "Після виправлення", "Невалідні", "Помилки", "Промов з позицією", "Цитат відхилено"], """
            SELECT r.model, r.prompt_version, r.settings->>'temperature', max(r.run_no), count(*),
                   count(*) FILTER (WHERE r.status = 'ok' AND r.attempts = 1), count(*) FILTER (WHERE r.status = 'ok' AND r.attempts > 1),
                   count(*) FILTER (WHERE r.status = 'invalid'), count(*) FILTER (WHERE r.status = 'error'),
                   (SELECT count(*) FROM stances st
                    WHERE st.model = r.model AND st.prompt_hash = r.prompt_hash AND st.settings_hash = r.settings_hash),
                   coalesce((SELECT round(100.0 * count(*) FILTER (WHERE a.verification = 'rejected') / nullif(count(*), 0), 1) || ' %'
                             FROM arguments a JOIN analysis_runs x USING (run_id)
                             WHERE x.model = r.model AND x.prompt_hash = r.prompt_hash AND x.settings_hash = r.settings_hash), '')
            FROM analysis_runs r
            GROUP BY r.model, r.prompt_version, r.prompt_hash, r.settings_hash, r.settings
            ORDER BY r.model, r.prompt_version, r.settings->>'temperature'
            """, cancellationToken);

        md.AppendLine("## Сторінки").AppendLine();
        md.AppendLine("Що побудував останній `materialize`; швидкість сторінок — у [`web-performance.md`](web-performance.md).").AppendLine();
        await TableAsync(md, ["Показник", "Значення"], StatsSql("materialize"), cancellationToken);

        md.AppendLine("## Звіти для ручного розбору").AppendLine();
        md.AppendLine("| Файл | Рядків |").AppendLine("|---|---|");
        var files = reviewDirectory.Exists ? reviewDirectory.GetFiles("*.csv") : [];
        foreach (var file in files.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var lines = File.ReadLines(file.FullName).Count() - 1;
            md.AppendLine(CultureInfo.InvariantCulture, $"| `{file.Name}` | {lines} |");
        }

        md.AppendLine();
        output.Directory?.Create();
        await File.WriteAllTextAsync(output.FullName, md.ToString().ReplaceLineEndings("\n"), cancellationToken);
        LogWritten(logger, output.FullName);
        return output.FullName;
    }

    /// <summary>The key/value statistics of the last successful run of a stage.</summary>
    private static string StatsSql(string stage) => $"""
        SELECT key, value::text FROM jsonb_each(
            (SELECT stats FROM pipeline_runs WHERE stage = '{stage}' AND status = 'succeeded' ORDER BY run_id DESC LIMIT 1))
        ORDER BY key
        """;

    private async Task TableAsync(StringBuilder md, IReadOnlyList<string> header, string sql, CancellationToken cancellationToken)
    {
        var rows = await store.QueryAsync(sql, cancellationToken);
        md.AppendLine("| " + string.Join(" | ", header) + " |");
        md.AppendLine("|" + string.Concat(header.Select(_ => "---|")));
        foreach (var row in rows)
        {
            md.AppendLine("| " + string.Join(" | ", row.Select(v => v.Replace("|", "\\|", StringComparison.Ordinal))) + " |");
        }

        md.AppendLine();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote {Path}")]
    private static partial void LogWritten(ILogger logger, string path);
}
