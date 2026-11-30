**English** · [Українська](../uk/mcp.md)

# MCP server for Claude

> `src/Rada.Mcp` serves the facts of the site to Claude as a remote MCP server, read-only. The plan, the research behind
> it and the steps are in [plans/mcp.md](plans/mcp.md); how Claude answered the questions of that plan is in
> [reports/mcp-scenarios.md](reports/mcp-scenarios.md). The plugin that brings it to Claude with the rules of answering is
> in [plugin.md](plugin.md). State of 2026-11-30: it runs and is tested locally; it is not deployed yet.

## 1. What it is

A Streamable HTTP endpoint, `/mcp`, that Claude Code, claude.ai, Claude Desktop and the MCP connector of the Messages
API can call. It answers the questions people ask about the Verkhovna Rada (what happened to a bill, how the factions
voted, who spoke, how a deputy voted) with the same data the site shows: stored pages and a few tables, shaped for a
model. It calls no model itself: the language model still lives only in `Rada.Analysis`, and the model's conclusions
reach Claude only through one tool, labelled, and only when the server is told to offer them (§5).

## 2. Run it and connect

`aspire run` starts it as the `mcp` resource next to `api` and `web`, at **`http://localhost:5300/mcp`**. Outside the
AppHost:

```bash
. .claude/skills/rada-db/scripts/rada-env.sh          # ConnectionStrings__rada for the full database
dotnet run --project src/Rada.Mcp                      # http://localhost:5300/mcp, Development
```

| Client | How |
|---|---|
| Claude Code | `claude mcp add --transport http rada-local http://localhost:5300/mcp`, then ask in Ukrainian or English |
| MCP Inspector | `npx @modelcontextprotocol/inspector`, transport Streamable HTTP, URL as above (its origin `http://localhost:6274` is allowed in Development) |
| A script | `dotnet run tools/mcp-smoke.cs -- --url http://localhost:5300/mcp`: the tool list and the calls behind the questions of the plan, with times and sizes |
| claude.ai, Claude Desktop, Messages API | need a public HTTPS URL: after the deployment of [plans/mcp.md](plans/mcp.md), steps 3–5 |

## 3. Tools

| Tool | Answers | Arguments |
|---|---|---|
| `search_bills` | Which bill families match a number or words of a title | `query`, `limit` |
| `get_bill` | What happened to a bill: the bill, the other members of its family, the register's steps, every debate with its deciding votes | `number` (any member's, however typed) |
| `get_debate` | Who spoke in one debate (faction at the time, own votes, a verbatim excerpt) and every vote, the deciding ones by faction | `question_id`, or `number` with `stage` and `date`; `cursor` |
| `get_vote` | One roll-call vote by faction, and who voted otherwise than their faction's majority; the whole roll call on request | `vote_event_id`, `deputies` = `deviating` \| `all`, `faction`, `cursor` |
| `search_deputies` | Which deputies carried a name, with the mandate and the last faction | `query`, `limit` |
| `get_deputy` | A deputy at a glance: factions over time, votes by year, how often against the faction majority, the bills spoken on | `rada_id` |
| `get_deputy_votes` | A deputy's votes as a table, with the faction at the moment and its result; with `against_faction_majority`, the first page sums them all up by year and by bill | `rada_id`, `bill`, `from`, `to`, `deciding_only`, `against_faction_majority`, `limit`, `cursor` |
| `search_speeches` | Paragraphs of the speeches on one bill family, verbatim with `segment_id`, by words, speaker and stage | `bill`, `query`, `speaker_rada_id`, `stage`, `cursor` |
| `get_speech` | One speech in full, paragraph by paragraph | `speech_id`, `cursor` |
| `get_coverage` | Sources, versions, period, counts, rules, licences, where to report an error | — |
| `get_model_conclusions` | The model's reading of speeches, with the warning; offered only when switched on (§5) | `bill`, `stage`, `speaker_rada_id`, `stance`, `argument_polarity`, `cursor` |
| `check_answer` | Whether the quotes and vote numbers of a draft answer are the data's: each quote verbatim in the paragraph it cites, each number (the totals, a faction's, a deputy's choice) as in the roll call; for every item that differs, the transcript's words and the data's numbers ([plans/plugin.md](plans/plugin.md) §5) | `quotes` (`segment_id`, `text`), `votes` (`vote_event_id`, `for` … `absent`, `faction`, `rada_id`, `choice`) |

Every tool is annotated read-only, idempotent, not destructive and closed-world, with a title. The descriptions repeat
the rules that concern each tool, because a client may not show the server's instructions to the model
(`Rada.Mcp/ServerInstructions.cs`, 2,124 characters of the 4,096 Claude Code keeps; the last rule asks for `check_answer`
before an answer is shown).

## 4. The answers

The rules, in order of how much they matter to a model reading them (plan §9.1):

- **One compact JSON, the same in the text block and in `structuredContent`.** snake_case, Cyrillic as is, absent fields
  left out. Tables of many alike rows are `columns` once and `rows` as arrays.
- **No output schema, on purpose.** Claude Code validates `structuredContent` against a tool's output schema and fails
  the call on a mismatch. The schema the SDK derives from the answer types required every field (the answers leave
  absent ones out), and JSON Schema's `date-time` needs an offset that the Kyiv local times of the data do not have:
  question 1 failed that way on 2026-11-28 (`402bc96`). The specification allows structured content without a schema.
- **The meaning of a vote is spelled out.** `for_means` is "for the bill", "against the bill" (a resolution to cancel
  an adoption, a rejection), "for the amendment", "procedural decision" and a few more; `result` is
  `[for, against, abstain, not_voting, absent]`.
- **A faction is the official membership at the moment** of the speech or vote (`faction_memberships`), never the code
  the portal writes in each roll-call file; `get_vote` says for how many deputies that code differs.
- **"Against the faction majority" follows one rule** (`FactionMajority`): "for" against "not for" among the members
  present; absent, non-affiliated, ties and factions under five present are not counted. The rule is in the answer.
- **Sources and identifiers to cite:** `source` per block (`rada_data`, `parlamint`, `vote`, `speech_llm`),
  `vote_event_id`, `segment_id`, `speech_id`, `question_id`, the transcript and the bill card on rada.gov.ua, and
  `data` with the pipeline version, the build time of the pages and `contract`, the version of the answers' contract
  that the plugin's skill is written for (`McpTerms.Contract`, 1 since `check_answer`).
- **The unknown is said:** "not a deputy on the date", `guest`, "votes only" after 2023-11-10, a family without a card
  in the register, `null` with a reason.
- **24 KB at most.** Longer lists are paged: `next_cursor` comes back as it was given. Checked on the full database:
  every family, deputy and debate, and the longest speeches and roll calls (§7).
- **Errors are results, not exceptions:** `isError` with `error` (`not_found`, `invalid_argument`), a message and the
  call to make instead; a registered bill that was never debated is described.

Sizes on the full database (2026-11-28, Release, warm): `get_bill("5599")` 12.6 KB, `get_vote(15540)` 3.8 KB,
`get_debate("5599", R1)` 7.6 KB, `get_deputy(285)` 5.4 KB, `search_bills` 0.6–1.3 KB; median of every family 2.5 KB,
of every debate 2.1 KB; the largest answer 22.2 KB. Most calls take 5–30 ms.

**On the wire** the SDK escapes every non-ASCII character in the JSON-RPC message (`В…`), and it cannot be
configured: an answer of 12.6 KB travels as about 37 KB, with the text and `structuredContent` both escaped. Clients
decode it, so the model sees the same characters; only the transfer is larger.

## 5. The model's conclusions

`get_model_conclusions` is registered only when `Mcp:ServeModelConclusions` is `true`; the AppHost's demo switch
(`aspire run --launch-profile demo`) sets it, as it sets `Site:ShowModelConclusions` for the site. Off, the tool is not
listed at all, and `get_coverage` says that the conclusions exist and why they are not served. On, every answer begins
with "MODEL CONCLUSIONS, NOT FACTS", gives the model, the prompt version, how many runs agreed, the quote check
(`exact`, `snapped`), and keeps the model's claims apart from the verbatim quotes. A public server keeps it off until a
person has measured the quality of the reading (MVP step S3; plan §10).

## 6. Guards and configuration

The `Mcp` section of the configuration (`Rada.Mcp/McpSettings.cs`):

| Setting | Default | What |
|---|---|---|
| `ServeModelConclusions` | `false` | §5 |
| `AllowedOrigins` | none (Development: the MCP Inspector's) | a request with an `Origin` not listed gets 403; without `Origin` (Claude, Claude Code, scripts) it passes |
| `TrustForwardedHeaders` | `false` | take the client's address from `X-Forwarded-For` behind a TLS proxy (the cloud) |
| `Limits:CallsPerMinute` | 120 (Development 6,000) | all clients together, token bucket, then 429 with `Retry-After` |
| `Limits:CallsPerMinutePerAddress` | 30 (Development 6,000) | one address outside Anthropic's shared ranges (`160.79.104.0/21`, `153.61.208.0/20`) |
| `Limits:Concurrent` | 8 | calls answered at once; twice as many wait |
| `Limits:MaxRequestBytes` | 65,536 | 413 above it |
| `Limits:TimeoutSeconds` | 10 | the request is cancelled after it |

Requests from claude.ai and the Messages API all come from Anthropic's few addresses, so a limit per address would
throttle every Claude user together: the global limits bound the whole server, the per-address one applies outside
those ranges. The database session is read-only (`default_transaction_read_only`) with a 5 s statement timeout.
`/alive` and `/health` answer `Healthy` or `Unhealthy` in every environment. The server is stateless: no session, `GET
/mcp` gets 405. A log line per call has the tool, the time, the size and whether it failed, never the arguments.

## 7. How it is checked

- **Unit tests** (`Rada.Core.Tests/Mcp`, 56): `for_means`, the faction majority, cursors, the budget on a synthetic
  debate of 300 votes and 160 speeches and on a family too large for one answer, every row exactly once over the
  pages, resolution titles, the roll call, the model's conclusions kept apart, the summary of a deputy's votes against the faction majority,
  `check_answer` (quotes with ellipses, another paragraph, the nearest words; totals, a faction, a deputy; the largest check within the budget).
- **End to end** (`Rada.Mcp.Tests`, 70): the SDK's own client against the server on the 5599 fixtures: the tool list
  and annotations, every tool compared with the stored page and the tables, errors, paging, the guards (429, 403, 413,
  405, the probes in Production, the read-only session), the conclusions switch. The roll call by faction adds up to
  the stored tallies for every fixture vote. `check_answer` on real paragraphs and votes. `PluginTests` keep the plugin
  consistent with the server: the skill names every tool and no other, for the contract the server states.
- **The full database:** `tools/mcp-smoke.cs` (the calls behind the plan's questions, paging of the largest debate and
  roll call) and a scan of 9,503 calls (every family, deputy and debate, the most split votes, the 30 longest
  speeches): 0 errors, 0 answers over 24 KB.
- **A real client:** Claude Code 2.1.327 asked the 15 questions of the plan with only this server connected:
  [reports/mcp-scenarios.md](reports/mcp-scenarios.md).

## 8. Limits

- No semantic search across the convocation: `search_speeches` searches one bill family by words (M6 brings
  embeddings).
- Transcripts end on 2023-11-10 (ParlaMint-UA 4.0.1); later bills have votes only.
- Not deployed: claude.ai and the Messages API need the public URL of plan steps 3–5, and the serving snapshot of step
  3 (`publish`) is not built yet, so `data` carries the build of the pages rather than a snapshot id.
- What claude.ai shows the model of `structuredContent` and whether it shows the server's instructions are still not
  documented; checked after deployment.
