using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Rada.Data.Reports;

namespace Rada.Pipeline.Reports;

/// <summary>
/// <c>bill &lt;number&gt;</c>: everything the data says about a bill family, without any LLM — members,
/// passage, debates with their stage, votes with their meaning and faction breakdown, speeches with
/// the speaker's faction on the day and own votes. The M1 milestone check and the seed of M2 pages.
/// </summary>
public sealed partial class BillFactsStage(ReportStore store, ILogger<BillFactsStage> logger)
{
    private static readonly JsonSerializerOptions Output = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<JsonObject> BuildAsync(string number, CancellationToken cancellationToken)
    {
        var family = await store.ScalarAsync("SELECT family_key FROM bills WHERE number = $1", cancellationToken, number);
        if (family.Length == 0)
        {
            throw new InvalidOperationException($"Bill {number} is not in the bills table.");
        }

        var members = await store.QueryAsync("""
            SELECT number, coalesce(role, ''), type, title, coalesce(current_phase, ''), coalesce(current_phase_date::text, '')
            FROM bills WHERE family_key = $1 ORDER BY length(number), number
            """, cancellationToken, family);
        var passings = await store.QueryAsync("""
            SELECT p.passed_on::text, p.title FROM bill_passings p JOIN bills b USING (bill_id) WHERE b.number = $1 ORDER BY p.ord
            """, cancellationToken, family);

        var debates = new JsonArray();
        foreach (var d in await store.QueryAsync("""
            SELECT d.question_id::text, d.debate_date::text, coalesce(d.number, ''), d.stage, q.title
            FROM debates d JOIN agenda_questions q USING (question_id)
            WHERE d.family_key = $1 ORDER BY d.debate_date, d.question_id
            """, cancellationToken, family))
        {
            var (questionId, date) = (long.Parse(d[0], System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(d[1], System.Globalization.CultureInfo.InvariantCulture));
            var votes = await VotesAsync(questionId, date, cancellationToken);
            debates.Add(new JsonObject
            {
                ["question_id"] = questionId,
                ["date"] = d[1],
                ["number"] = d[2],
                ["stage"] = d[3],
                ["title"] = d[4],
                ["source_urls"] = new JsonArray([.. (await store.QueryAsync("""
                    SELECT DISTINCT s.source_url FROM sittings s JOIN utterances u USING (sitting_id) WHERE u.question_id = $1 AND s.sitting_date = $2
                    """, cancellationToken, questionId, date)).Select(r => (JsonNode?)JsonValue.Create(r[0]))]),
                ["votes"] = votes,
                ["speeches"] = await SpeechesAsync(questionId, date, votes, cancellationToken),
            });
        }

        LogBuilt(logger, number, debates.Count);
        return new JsonObject
        {
            ["family"] = new JsonObject
            {
                ["key"] = family,
                ["members"] = new JsonArray([.. members.Select(m => (JsonNode?)new JsonObject
                {
                    ["number"] = m[0], ["role"] = m[1], ["type"] = m[2], ["title"] = m[3], ["current_phase"] = m[4], ["current_phase_date"] = m[5],
                })]),
                ["passings"] = new JsonArray([.. passings.Select(p => (JsonNode?)new JsonObject { ["date"] = p[0], ["title"] = p[1] })]),
                ["source"] = "rada_data",
            },
            ["debates"] = debates,
        };
    }

    public static string Serialize(JsonObject facts) => facts.ToJsonString(Output);

    private async Task<JsonArray> VotesAsync(long questionId, DateOnly date, CancellationToken cancellationToken)
    {
        var votes = new JsonArray();
        foreach (var v in await store.QueryAsync("""
            SELECT v.vote_event_id::text, to_char(v.at, 'YYYY-MM-DD"T"HH24:MI:SS'), v.title, coalesce(v.kind, ''), coalesce(v.polarity::text, ''),
                   coalesce(v.target_number, ''), coalesce(v.amendment_no::text, ''), v.votes_for::text, v.votes_against::text,
                   v.abstain::text, v.not_voting::text, v.absent::text, coalesce(v.adopted::text, ''), coalesce(v.anchor_segment_id, '')
            FROM vote_events v
            WHERE v.question_id = $1
              AND v.vote_event_id IN (SELECT vote_event_id FROM chron_events WHERE event_date = $2 AND kind = 'vote')
            ORDER BY v.at
            """, cancellationToken, questionId, date))
        {
            var byFaction = await store.QueryAsync("""
                SELECT f.name,
                       count(*) FILTER (WHERE r.choice = 1), count(*) FILTER (WHERE r.choice = 2), count(*) FILTER (WHERE r.choice = 3),
                       count(*) FILTER (WHERE r.choice = 4), count(*) FILTER (WHERE r.choice = 0)
                FROM vote_records r JOIN rada_factions f ON f.code = r.faction_code
                WHERE r.vote_event_id = $1 GROUP BY f.name ORDER BY count(*) DESC
                """, cancellationToken, int.Parse(v[0], System.Globalization.CultureInfo.InvariantCulture));
            votes.Add(new JsonObject
            {
                ["vote_event_id"] = int.Parse(v[0], System.Globalization.CultureInfo.InvariantCulture),
                ["at"] = v[1], ["title"] = v[2], ["kind"] = v[3], ["polarity"] = v[4], ["target_number"] = v[5], ["amendment_no"] = v[6],
                ["for"] = v[7], ["against"] = v[8], ["abstain"] = v[9], ["not_voting"] = v[10], ["absent"] = v[11], ["adopted"] = v[12],
                ["anchor_segment_id"] = v[13],
                ["by_faction"] = new JsonArray([.. byFaction.Select(f => (JsonNode?)new JsonObject
                {
                    ["faction"] = f[0], ["for"] = f[1], ["against"] = f[2], ["abstain"] = f[3], ["not_voting"] = f[4], ["absent"] = f[5],
                })]),
                ["source"] = "vote",
            });
        }

        return votes;
    }

    private async Task<JsonArray> SpeechesAsync(long questionId, DateOnly date, JsonArray votes, CancellationToken cancellationToken)
    {
        var voteIds = votes.Select(v => (int)v!["vote_event_id"]!).ToArray();
        var speeches = new JsonArray();
        foreach (var s in await store.QueryAsync("""
            SELECT s.speech_id, s.person_id, p.full_name, s.speech_type, s.amendment_no::text, s.words::text, s.segment_ids[1],
                   (SELECT f.name FROM vote_records r
                      JOIN vote_events v USING (vote_event_id)
                      JOIN rada_factions f ON f.code = r.faction_code
                    WHERE r.rada_id IN (SELECT rada_id FROM person_links l WHERE l.person_id = s.person_id) AND v.at::date = s.debate_date
                    LIMIT 1),
                   (SELECT string_agg(rada_id::text, ',') FROM person_links l WHERE l.person_id = s.person_id)
            FROM speeches s JOIN persons p USING (person_id)
            WHERE s.question_id = $1 AND s.debate_date = $2
            ORDER BY s.ord
            """, cancellationToken, questionId, date))
        {
            var ownVotes = s[8].Length == 0 ? [] : await store.QueryAsync("""
                SELECT vote_event_id::text, choice::text FROM vote_records
                WHERE rada_id = ANY(string_to_array($1, ',')::int[]) AND vote_event_id = ANY($2)
                ORDER BY vote_event_id
                """, cancellationToken, s[8], voteIds);
            speeches.Add(new JsonObject
            {
                ["speech_id"] = s[0],
                ["speaker"] = new JsonObject
                {
                    ["person_id"] = s[1], ["name"] = s[2], ["faction_at_debate"] = s[7], ["rada_ids"] = s[8], ["source"] = "rada_data",
                },
                ["speech_type"] = s[3],
                ["amendment_no"] = s[4],
                ["words"] = s[5],
                ["first_segment_id"] = s[6],
                ["own_votes"] = new JsonArray([.. ownVotes.Select(v => (JsonNode?)new JsonObject
                {
                    ["vote_event_id"] = v[0], ["choice"] = ChoiceName(v[1]), ["source"] = "vote",
                })]),
            });
        }

        return speeches;
    }

    private static string ChoiceName(string code) => code switch
    {
        "1" => "for",
        "2" => "against",
        "3" => "abstain",
        "4" => "not_voting",
        "0" => "absent",
        _ => code,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Bill {Number}: {Debates} debates")]
    private static partial void LogBuilt(ILogger logger, string number, int debates);
}
