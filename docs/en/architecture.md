**English** · [Українська](../uk/architecture.md)

# Architecture

> The build pipeline, the services that serve its result, the database schema and the technologies. Stages and services marked *(planned)* do not exist yet; the [roadmap](roadmap.md) says when they come. Today `all` runs `fetch → migrate → ingest-parlamint → ingest-rada → link-persons → align → debates → materialize → report`; `analyze` and `verify-quotes` run separately ([running](running.md)).

## 1. Pipeline and services

```mermaid
flowchart TB
    subgraph OFF["Offline: Rada.Pipeline (CLI, every stage idempotent)"]
        F[fetch] --> IP[ingest-parlamint] & IR[ingest-rada]
        IP --> L[link-persons]
        IR --> L
        L --> A[align]
        A --> DB2[debates]
        DB2 --> VS["vote-semantics<br/>(in debates)"]
        VS --> AN["analyze<br/>(Rada.Analysis, LLM)"]
        AN --> VF[verify-quotes]
        VF --> DS["discrepancies<br/>(planned)"]
        DS --> AM["argument-map<br/>(LLM, planned)"]
        AM --> M[materialize]
    end
    PG[("PostgreSQL 18<br/>+ pgvector")]
    OFF <--> PG
    subgraph ON["Online"]
        API["Rada.Api<br/>prebuilt pages + search<br/>+ open-question agent (planned)"]
        WEB["Rada.Web<br/>(Blazor SSR)"]
        BOT["Rada.Bot<br/>(planned)"]
        MCP["Rada.Mcp<br/>MCP server for Claude"]
    end
    PG --> API
    PG --> MCP
    API --> WEB
    API --> BOT
    MCP --> CLAUDE["Claude: Code, claude.ai,<br/>Desktop, Messages API"]
    EVAL["Rada.Eval (Python, planned)<br/>gold sets · baselines · reports"] <--> PG
    OL["Ollama: bge-m3,<br/>local LLMs"] -.-> AN
    CL["Cloud LLM<br/>(not used: local models only)"] -.-> AN
    OL -.-> API
```

### Build stages

| Stage | What it does | Deterministic | Idempotency key |
|---|---|---|---|
| `fetch` | Downloads the Rada data, writes the manifest | yes | ETag / Last-Modified, file SHA-256 |
| `ingest-parlamint` | Streaming TEI parsing (`XmlReader`): sittings, utterances, paragraphs with order, language and time, stage directions from the hall; persons, organisations, affiliations, relations | yes | `xml:id` |
| `ingest-rada` | Deputies, faction codes, agenda questions with reporters, chronology events, votes, roll-call records, bills, passing stages | yes | `rada_id`, `id_question`, `id_event`, `bill_id` |
| `link-persons` | ParlaMint person ↔ `rada_id` (algorithms §1) | yes | ID pair |
| `align` | Utterance ↔ question; «За-NNN» ↔ vote (algorithms §2–§3) | yes | `xml:id` of the utterance or paragraph |
| `debates` | Bill families, stages, speeches, speech type (algorithms §4, §6) | yes | (`id_question`, person) |
| `vote-semantics` | Type and polarity of every vote (algorithms §5); part of `debates` | yes | `id_event` |
| `analyze` | Arguments and stance in a speech (algorithms §7) | **no** (LLM) | hash(speech text, prompt version, model, run number) |
| `verify-quotes` | Quote verification: `exact` / `snapped` / `rejected` (algorithms §8) | yes | `argument_id` |
| `discrepancies` *(planned, M5)* | "Said ↔ voted" discrepancies (algorithms §9) | yes | (speech, vote) |
| `argument-map` *(planned, M5)* | Grouping of arguments and a summary (algorithms §10) | partly | input hash |
| `materialize` | JSON pages of bills and deputies, search indexes | yes | pipeline version |

Every stage writes a row with statistics to `pipeline_runs`, and reports for manual review to `data/review/`:
- `unresolved_speakers.csv`;
- `unaligned_utterances.csv`;
- `unknown_vote_kinds.csv`.

A rerun updates records by their natural keys and duplicates nothing.

### Why precompute

- **Volume of analysis:** the overlap period has 16,158 speeches on bills (median 159 words, p90 379). One full pass is on the order of 20 million input and 4 million output tokens (estimate: ~1.2 thousand input tokens and ~250 output tokens per speech).
- **One-time cost:** results are cached by the hash of the speech, the prompt and the model, so we pay for them once per prompt version. Visitors do not run the LLM.
- **Pages are served instantly and identically to everyone.** They can even be exported as a static site for a public demo.

### Online

- **`Rada.Api`** (ASP.NET Core, read-only): prebuilt pages, search and, *planned for M6*, the open-question agent (algorithms §11) with limits and a cache.
- **`Rada.Web`** (Blazor, static server-side rendering): bill, deputy and search pages. It is the project's main showcase.
- **`Rada.Bot`** *(planned, M6)*: a thin client of the API. It finds a bill by number or title and shows cards with buttons.
- **`Rada.Mcp`** (ASP.NET Core, read-only, a stateless MCP server over Streamable HTTP): the same facts for Claude as tools, in compact answers with sources and identifiers to cite; the model's conclusions only through their own tool, and only when switched on. It calls no model ([mcp.md](mcp.md)). The plugin `plugins/askaboutrada` brings it to Claude with a skill that routes questions, shapes the answers and has every quote and vote number checked by the server's `check_answer` ([plugin.md](plugin.md)).

---

## 2. Data model

The sources' natural keys are stored as they are: `xml:id` from ParlaMint, `rada_id`, `id_question`, `id_event`, `bill_id`. Surrogate keys are introduced only for derived entities.

| Group | Table | Key fields |
|---|---|---|
| **Snapshots** | `source_snapshots` | `source`, `version`, `fetched_at`, `manifest` (jsonb) |
| | `pipeline_runs` | `version`, `git_sha`, `stage`, `started_at`, `finished_at`, `stats` (jsonb) |
| **People and organisations** | `persons` | `person_id` (ParlaMint `xml:id`), `full_name`, `short_key`, `birth_date`, `sex`, `photo_url` |
| | `deputies` | `rada_id`, `full_name`, `birth_date`, `photo_id`, `date_begin`, `date_end`, `profile_url` |
| | `faction_memberships` | `rada_id`, `faction_code`, `from_at`, `to_at` — faction membership with exact times (from `mps-trans_fr.csv`) |
| | `person_links` | `person_id`, `rada_id`, `method` (`photo+name_birth` / `photo` / `name_birth` / `manual`), `confidence` |
| | `orgs`, `org_relations` | `org_id`, `kind` (party / parliamentaryGroup / government / parliament), names; `coalition` / `opposition` / `renaming` with dates |
| | `affiliations` | `person_id`, `org_id`, `role`, `from_date`, `to_date` |
| | `rada_factions` | `code`, `name`, `type` (faction / group) |
| **Transcripts** | `sittings` | `sitting_id` (= file ID), `date`, `meeting_no`, `source_url`, `snapshot_id` |
| | `utterances` | `utterance_id`, `sitting_id`, `ord`, `person_id`, `role` (chair / regular / guest), `started_at`, `question_id`, `align_method` (`direct` / `fill` / `none`) |
| | `segments` | `segment_id`, `utterance_id`, `ord`, `lang`, `text` (original), `text_norm`, `tsv`, `embedding vector(1024)` |
| | `stage_notes` | `sitting_id`, `ord`, `kind` (narrative / comment / vocal), `text` |
| **Rada process** | `agenda_questions` | `question_id`, `date`, `number`, `init_kind`, `title`, `family_key` |
| | `question_reporters` | `question_id`, `type` (D / S), `who`, `name`, `rada_id` |
| | `chron_events` | `question_id`, `at`, `type` (speech / vote / registration), `name`, `vote_event_id` |
| | `vote_events` | `vote_event_id`, `question_id`, `at`, `title`, `kind`, `polarity`, `stage`, `for`, `against`, `abstain`, `not_voting`, `absent`, `adopted`, `anchor_segment_id` |
| | `vote_records` | `vote_event_id`, `rada_id`, `faction_code` (as in the source; not the faction at the time of the vote), `choice` (`absent` / `for` / `against` / `abstain` / `not_voting`) |
| | `bills`, `bill_passings` | `bill_id`, `number`, `family_key`, `role` (main / alternative / revised / resolution), `type`, `title`, `registered_at`, `initiator`, `source_url`; stages with dates |
| **Derived** | `debates` | `debate_id`, `family_key`, `question_id`, `date`, `stage` |
| | `speeches` | `speech_id`, `debate_id`, `person_id`, `speech_type`, `segment_ids[]`, `text_hash`, `amendment_no` |
| **Analysis** | `analysis_runs` | `speech_id`, `model`, `prompt_version`, `run_no`, `output` (jsonb), `tokens_in`, `tokens_out`, `latency_ms` |
| | `stances` | `speech_id`, `label`, `target`, `agreement` (e.g. 5/5), `rationale`, `model`, `prompt_version` |
| | `arguments` | `argument_id`, `speech_id`, `claim`, `polarity`, `segment_id`, `quote`, `char_start`, `char_end`, `verification` |
| | `discrepancies` | `speech_id`, `vote_event_id`, `rule_id`, `explanation` |
| | `argument_clusters` | `family_key`, `polarity`, `label`, `member_ids[]` |
| **Serving** | `vote_faction_tallies` | `vote_event_id`, `faction_code` (as of the vote), for / against / abstain / not voting / absent |
| | `bill_pages` | `family_key`, `title`, `numbers[]` (all numbers of the family), `last_date`, `pipeline_version`, `built_at`, `payload` (json) |
| | `deputy_pages` | `rada_id` (the person's newer ID), `rada_ids[]`, `person_id`, `names`, `pipeline_version`, `built_at`, `payload` (json) |

**Indexes:**
- HNSW on `segments.embedding` (cosine);
- GIN on `segments.tsv`, and `pg_trgm` on bill titles (`bills.title`, `bill_pages.title`) and deputy names (`deputy_pages.names`); GIN on `bill_pages.numbers` and `deputy_pages.rada_ids`;
- B-tree on (`sitting_id`, `ord`), `question_id`, `family_key`;
- a covering (`rada_id`, `vote_event_id`) INCLUDE (`choice`) on `vote_records`: one deputy's votes are scattered across the table, one per heap page, and only with `choice` in the index does the query for a deputy's votes read the index instead of 24 thousand pages.

**Pages** are stored as `json`, not `jsonb`: they are finished documents that the API serves as they are. `json` keeps the text and the key order and is not re-serialised on every read. Nothing is searched inside pages.

---

## 3. Technologies

| Purpose | Technology |
|---|---|
| Language and platform | C# 15, .NET 11 |
| Local orchestration | Aspire 13: AppHost, dashboard, OpenTelemetry |
| Database | PostgreSQL 18 + pgvector + pg_trgm (image `pgvector/pgvector:pg18`) |
| Database access | EF Core 10 with the Npgsql provider: the model, migrations (`DatabaseMigrator`), LINQ for plain reads and `ExecuteUpdate`/`ExecuteDelete`; SQL through `SqlQuery` where a query needs PostgreSQL (GIN and trigram indexes, `WITH ORDINALITY`, `FILTER`, `LATERAL`, jsonb) or a tuned plan; binary `COPY` on the context's connection for bulk loading ([plans/ef-core.md](plans/ef-core.md)) |
| TEI parsing | `System.Xml.XmlReader` (streaming) |
| CLI | System.CommandLine |
| LLM calls | Microsoft.Extensions.AI (`IChatClient`, structured output through C# types, `UseOpenTelemetry()`); a cloud provider, and OllamaSharp for local models |
| Embeddings | Ollama, `bge-m3` (no E5-style prefixes) |
| Web | ASP.NET Core minimal APIs; Blazor (static server-side rendering) |
| Bot | Telegram.Bot |
| Tests | xUnit, Verify (snapshot), Testcontainers |
| Evaluation | Python 3.12, uv, pandas, scikit-learn, transformers (NLI baseline), matplotlib, Jinja2 (report) |
| CI | GitHub Actions: build, tests, check of prompts and reports |

There are no agent frameworks, on purpose. The pipeline is deterministic, and for the result to be trusted, every prompt and every tool call has to be visible in the code.
