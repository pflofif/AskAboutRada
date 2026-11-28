using Microsoft.Extensions.Logging;
using Rada.Data.Reports;
using Rada.Pipeline.Review;

namespace Rada.Pipeline.Reports;

/// <summary>
/// <c>sample-gold</c>: CSV templates for the manual gold sets of M1 (docs/en/evaluation.md): G1 alignment,
/// G4 vote kinds, G2b speech types. Sampling is stratified and deterministic (ordered by an md5 of
/// the id with a fixed salt), so the same database gives the same sample. Existing files are never
/// overwritten: they may already hold labels.
/// </summary>
public sealed partial class GoldSampleStage(ReportStore store, ILogger<GoldSampleStage> logger)
{
    private const string Salt = "askaboutrada-gold-v1";

    public async Task RunAsync(DirectoryInfo goldDirectory, CancellationToken cancellationToken)
    {
        await WriteAsync(goldDirectory, "g1_alignment.csv",
            ["utterance_id", "date", "role", "method", "speaker", "assigned_question_id", "assigned_question", "text", "source_url", "correct_question_id", "note"],
            $"""
            WITH ranked AS (
                SELECT u.utterance_id, s.sitting_date, u.role, u.align_method, coalesce(p.full_name, ''), u.question_id, q.title,
                       left((SELECT string_agg(g.text, ' ' ORDER BY g.ord) FROM segments g WHERE g.utterance_id = u.utterance_id), 300),
                       s.source_url,
                       row_number() OVER (PARTITION BY u.role, CASE WHEN u.role = 'regular' THEN u.align_method END
                                          ORDER BY md5(u.utterance_id || '{Salt}')) AS n
                FROM utterances u JOIN sittings s USING (sitting_id)
                LEFT JOIN persons p USING (person_id) LEFT JOIN agenda_questions q USING (question_id)
                WHERE u.align_method IN ('direct', 'fill'))
            SELECT * FROM ranked
            WHERE (role = 'regular' AND align_method = 'direct' AND n <= 150) OR (role = 'regular' AND align_method = 'fill' AND n <= 70)
               OR (role = 'chair' AND n <= 60) OR (role = 'guest' AND n <= 20)
            ORDER BY sitting_date, utterance_id
            """, cancellationToken);

        await WriteAsync(goldDirectory, "g4_vote_kinds.csv",
            ["vote_event_id", "date", "title", "kind", "polarity", "rule_id", "chair_context", "correct_kind", "correct_polarity", "note"],
            $"""
            WITH ranked AS (
                SELECT v.vote_event_id, v.at::date, v.title, v.kind, v.polarity, v.rule_id,
                       coalesce((SELECT string_agg(g2.text, ' ' ORDER BY g2.ord) FROM segments g
                                   JOIN segments g2 ON g2.utterance_id = g.utterance_id AND g2.ord BETWEEN g.ord - 3 AND g.ord
                                 WHERE g.segment_id = v.anchor_segment_id), ''),
                       row_number() OVER (PARTITION BY v.kind ORDER BY md5(v.vote_event_id::text || '{Salt}')) AS n
                FROM vote_events v
                WHERE v.kind IS NOT NULL AND v.kind <> 'registration')
            SELECT * FROM ranked WHERE n <= 20 ORDER BY kind, vote_event_id
            """, cancellationToken);

        await WriteAsync(goldDirectory, "g2b_speech_types.csv",
            ["speech_id", "date", "speaker", "speech_type", "amendment_no", "words", "text", "correct_type", "note"],
            $"""
            WITH ranked AS (
                SELECT s.speech_id, s.debate_date, p.full_name, s.speech_type, s.amendment_no, s.words,
                       left((SELECT string_agg(g.text, ' ' ORDER BY array_position(s.segment_ids, g.segment_id))
                             FROM segments g WHERE g.segment_id = ANY(s.segment_ids)), 400),
                       row_number() OVER (PARTITION BY s.speech_type ORDER BY md5(s.speech_id || '{Salt}')) AS n
                FROM speeches s JOIN persons p USING (person_id))
            SELECT * FROM ranked WHERE n <= 30 ORDER BY speech_type, speech_id
            """, cancellationToken);
    }

    private async Task WriteAsync(DirectoryInfo directory, string fileName, IReadOnlyList<string> header, string sql, CancellationToken cancellationToken)
    {
        if (File.Exists(Path.Combine(directory.FullName, fileName)))
        {
            LogKept(logger, fileName);
            return;
        }

        var rows = await store.QueryAsync(sql, cancellationToken);
        // The query returns the sample columns plus the row number; the label columns start empty.
        var labelColumns = header.Count - (rows.Count > 0 ? rows[0].Count - 1 : 0);
        var path = await ReviewCsv.WriteAsync(directory, fileName, header,
            rows.Select(r => (IReadOnlyList<object?>)[.. r.Take(r.Count - 1), .. Enumerable.Repeat<object?>("", labelColumns)]), cancellationToken);
        LogWritten(logger, path, rows.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Wrote {Path} ({Rows} rows to label)")]
    private static partial void LogWritten(ILogger logger, string path, int rows);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{File} exists and may hold labels; not overwritten")]
    private static partial void LogKept(ILogger logger, string file);
}
