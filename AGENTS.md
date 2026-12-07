**English** · [Українська](docs/uk/agents.md)

# AGENTS.md — AskAboutRada

Guidance for coding agents working in this repository. The design lives in [docs/en/](docs/en/): [design](docs/en/design.md), [data](docs/en/data.md), [architecture](docs/en/architecture.md), [algorithms](docs/en/algorithms.md), [API](docs/en/api.md), [evaluation](docs/en/evaluation.md); read the relevant section before changing a stage. `README.md` is only the idea and the main points. The audit of v1 and the domain knowledge map are in [docs/en/analysis/](docs/en/analysis/).

## What this is

A build pipeline that stitches Verkhovna Rada transcripts (ParlaMint-UA, TEI XML) to official Rada open data (agenda chronology, roll-call votes, deputies, bills), then uses an LLM only to read speeches (arguments + stance), with every claim verified by code. Results are precomputed and served read-only.

## Layout

| Path | What |
|---|---|
| `src/Rada.Core` | Domain types and **pure** deterministic logic (no IO): name keys, bill numbers and search queries, deputy roster, faction history, person linking, transcript alignment, vote anchors and semantics, faction majority, debates and speech types; the page contract and builder (`Pages/`) |
| `src/Rada.Data` | The EF Core model (`RadaDbContext`, `Model/`: one configuration per table) and its migrations (`Migrations/`, applied by `DatabaseMigrator`), one store per stage (binary COPY, upserts); `Pages/PagesStore` is the API's read side ([plans/ef-core.md](docs/en/plans/ef-core.md)) |
| `src/Rada.Pipeline` | CLI with one command per stage; readers of ParlaMint TEI and Rada open data live in `Ingest/` |
| `src/Rada.Api` | Read-only minimal API: stored pages as they are, search, a deputy's votes, speeches, meta |
| `src/Rada.Mcp` | Read-only MCP server for Claude (stateless Streamable HTTP on `/mcp`): tools over the stored pages, guards for a public endpoint; projections in `Rada.Core/Mcp`, reads in `Rada.Data/Mcp` ([docs/en/mcp.md](docs/en/mcp.md)) |
| `plugins/askaboutrada` | The plugin for Claude: the MCP server's configuration (`.mcp.json`), the skill `ask` (how to answer questions about the Rada with the server's tools, in English like all agent instructions), and eval cases for `claude plugin eval` (`evals/`). `.claude-plugin/marketplace.json` makes this repository its marketplace ([docs/en/plugin.md](docs/en/plugin.md)) |
| `src/Rada.Web` | Blazor Web App, static SSR only (no interactivity, no script): renders the API's JSON |
| `src/Rada.AppHost` | Aspire: PostgreSQL 18 + pgvector, `api`, `web`, `mcp` (http://localhost:5300/mcp); `pipeline` starts on demand |
| `src/Rada.ServiceDefaults` | OpenTelemetry, health checks, HTTP resilience |
| `tests/` | xUnit; `Rada.Pipeline.Tests`, `Rada.Api.Tests`, `Rada.Web.Tests` and `Rada.Mcp.Tests` run on a database built from `tests/fixtures/` in Testcontainers PostgreSQL (needs Docker); `Rada.Testing` holds the shared container, fixtures and stage runner; `Rada.AppHost.Tests` checks the AppHost's application model without starting it |
| `tests/fixtures/` | Two real plenary days around bill 5599 in the same layout as `data/` (rebuild with `make_fixtures.py`) |
| `tools/bench-pages.cs` | Times every page through the site and the API → `docs/{en,uk}/reports/web-performance.md` |
| `tools/screenshots.cs` | Screenshots of site pages at phone and desktop width, light and dark, through the Edge or Chrome already installed (DevTools protocol, no packages); reports content wider than the screen |
| `tools/mcp-smoke.cs` | Calls a running MCP server the way Claude would (the questions of the MCP plan, paging of the longest answers) and measures every answer; fails over the 24 KB budget |
| `eval/gold/` | Manual gold sets; templates come from `sample-gold` |
| `eval/review/` | A person's verdicts on the model's analysis (`export-review`), e.g. the M3 gate on 5599 |
| `eval/reports/` | Evaluation reports of analysis configurations (`analysis-report`), in `en/` and `uk/`; a prompt change ships with a new one |
| `eval/mcp-scenarios/` | Claude Code's answers to the questions of the MCP plan, model output kept once (the report is `docs/{en,uk}/reports/mcp-scenarios.md`) |
| `docs/en/`, `docs/uk/` | The documentation, the same tree and file names in each language (see "Languages"); `reports/` holds the generated reports committed to git (`data-quality.md`, `web-performance.md`); `docs/images/` holds the screenshots |
| `research/spikes/` | One-off Python scripts that produced the numbers in the design docs (`docs/en/data.md`, `docs/en/design.md`) — not production code; their guide is `docs/en/research-spikes.md` |
| `data/` | Not in git: `parlamint/`, `rada/`, `manifest.json`, `review/*.csv` |
| `.claude/skills/` | Agent skills for the repeated workflows of this repository (see "Skills" below; guide for people: [docs/en/skills.md](docs/en/skills.md)) |

## Commands

```bash
dotnet build AskAboutRada.slnx
dotnet test AskAboutRada.slnx                    # integration tests start a pgvector container
aspire run                                       # or: dotnet run --project src/Rada.AppHost
aspire run --launch-profile demo                 # the demo: the site shows the model's conclusions (Site:ShowModelConclusions), the MCP server offers them
claude mcp add --transport http rada-local http://localhost:5300/mcp   # connect Claude Code to the local MCP server

# Pipeline (database commands need ConnectionStrings__rada; the AppHost passes it)
. .claude/skills/rada-db/scripts/rada-env.sh     # outside the AppHost: exports it for the full database and defines q (psql)
dotnet run --project src/Rada.Pipeline -- all    # every stage below, in order
#   fetch → migrate → ingest-parlamint → ingest-rada → link-persons → align → debates → materialize → report
dotnet run --project src/Rada.Pipeline -- ingest-parlamint --force   # reread unchanged files too
dotnet run --project src/Rada.Pipeline -- bill 5599 --out data/review/bill-5599.json   # one page, built from the database as it is
dotnet run --project src/Rada.Pipeline -- sample-gold                # eval/gold templates, never overwrites

# Speech analysis (M3, local Ollama, not part of `all`): calls, then the quotes checked again without calls
dotnet run --project src/Rada.Pipeline -- analyze --set m3 --runs 3 --temperature 0.7 --dry-run
dotnet run --project src/Rada.Pipeline -- analysis-report            # eval/reports/{en,uk}/<date>-<commit>-<prompt>-<model>-t<T>.md, pages' configuration by default
dotnet run --project src/Rada.Pipeline -- export-review --bills 5599 # eval/review CSV for a person to judge, never overwrites

# Page speed: API and site in Release against the full database, then
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290

# Look at pages: 1280 and 390 px, light and dark (in Git Bash set MSYS_NO_PATHCONV=1, or /bills/… becomes a Windows path)
dotnet run tools/screenshots.cs -- --web http://localhost:5290 --out <dir> home=/ bill=/bills/5599 deputy=/deputies/325

# The MCP server: every answer of the plan's questions, its time and size
dotnet run tools/mcp-smoke.cs -- --url http://localhost:5300/mcp

# The plugin: its manifests, and its eval cases against the running server (each run costs money: about $3.5 for all)
claude plugin validate plugins/askaboutrada && claude plugin validate .
claude plugin eval plugins/askaboutrada --runs 1 --ablation none --mocks off --allow-tools "mcp__plugin_askaboutrada_rada__*" --no-publish --trust-plugin -j 3
```

## Skills

Repeated workflows of this repository are written down as skills in `.claude/skills/<name>/SKILL.md`, with the
commands that work on this machine and the traps already hit. Claude Code loads a skill when the task matches its
description, or on `/<name>`. Other agents: read the matching `SKILL.md` before the task; it is plain Markdown.
The guide for people, with the scripts and how to run them by hand, is [docs/en/skills.md](docs/en/skills.md).

| Skill | Use it |
|---|---|
| `rada-status` | At the start of a session, and for "where are we / what's next / what can be done without the GPU". Read-only |
| `rada-verify` | After a code change and before a commit: build and tests with compact output, analyzer fixes, test conventions |
| `rada-db` | For anything that needs the full database: the connection string, SQL that checks an assumption about the data, a rerun of stages with numbers before and after |
| `rada-site` | To run the API and the site locally and look at pages: screenshots at 1280 / 390 px, light / dark, the benchmark |
| `rada-long-run` | For any Ollama run: preflight, estimate, start, progress and time left, stop and resume, the steps after the run |
| `rada-prompt-iteration` | To change the speech-analysis prompt: one edit per spike draft, measurement, the acceptance rule, a new prompt version |
| `rada-handoff` | At the end of a session: docs, commits, the push of `main`, the prompt for the next session |
| `csharp-15` | For C# 15 / .NET 11 language features and their compiler errors (not project-specific) |

Skills are in English and point to `docs/en/progress.md` and this file instead of copying them. When a workflow
changes (a command, a path, a gate), update its skill in the same commit; a new skill gets a row here and in
`docs/en/skills.md` / `docs/uk/skills.md`.

## Rules

- **The LLM lives only in `Rada.Analysis`** (from milestone M3). Facts — votes, factions, dates, stages, reporters — come from data, never from a model. `Rada.Mcp` calls no model: Claude is the client, and the model's conclusions reach it only through `get_model_conclusions`, labelled, when `Mcp:ServeModelConclusions` is on.
- **Stages are idempotent.** Upsert by the sources' natural keys (`xml:id`, `rada_id`, `id_question`, `id_event`, `bill_id`); a rerun must not duplicate rows.
- **Never rewrite source text.** `segments.text` is what was said: the ParlaMint paragraph with inline stage directions ("(Шум у залі)") moved to `stage_notes` and whitespace collapsed, nothing else. Normalised forms go in separate columns.
- **Source data has errors; report, don't hide them.** Repairs and rejections go to CSVs in `data/review/` (e.g. `deputy_id_issues.csv`, `agenda_conflicts.csv`), counts go to the stage statistics in `pipeline_runs`.
- **Migrations are append-only.** A schema change is a change to the model plus an EF Core migration:
  `dotnet ef migrations add <Name> --project src/Rada.Data`, then its SQL as released,
  `dotnet ef migrations script <previous> <id> --project src/Rada.Data -o tests/Rada.Pipeline.Tests/Data/Migrations/<id>.sql`.
  Never edit a released migration: `MigrationScriptTests` compares each with its SQL as released, and `ModelTests`
  fails on a model change no migration has. Constraint and index names follow PostgreSQL's defaults (`PostgresNamesConvention`).
- **Times are Kyiv local time** in both sources; store them as `timestamp` (without time zone).
- **A faction at a moment comes from `faction_memberships`** (the deputies' transition statements), bounded by the mandate (`FactionTimeline`). Never from `vote_records.faction_code`: the portal regenerated the chronology with later membership, and the code is wrong for 13 % of votes before 2023-11.
- **Pages are a contract.** Their records live in `Rada.Core/Pages` and are shared by the pipeline, the API and the site; `materialize` stores them as `json`, the API serves them as they are. A change to a page record is a change to all three.
- **Index every column that references another table.** Replacing a sitting deletes rows; without an index on the referencing column each deleted row scans the whole referencing table.
- **Data access** (`Rada.Data`, [plans/ef-core.md](docs/en/plans/ef-core.md)): LINQ for plain reads, `ExecuteUpdate`/`ExecuteDelete`
  for set updates; SQL through `SqlQuery` with every column aliased to the property it fills (`AS "RadaId"`) where a query
  needs PostgreSQL or a tuned plan; binary `COPY` (`Sql.CopyAsync`, `Sql.UpsertAsync`) on the context's connection for bulk
  loading. Check the SQL of a new LINQ query (`ToQueryString()`, `EXPLAIN`) against the index it should use; the
  provider writes an array column's `Contains` as `@>` and an overlap as `&&`, which the GIN indexes serve. `ReportStore.QueryAsync` takes positional parameters: pass a lone `string[]` as `(object)array`.
- **Package versions are central** in `Directory.Packages.props`; warnings are errors (`Directory.Build.props`), including NuGet vulnerability warnings.
- **Logging** uses `[LoggerMessage]` source-generated methods.
- **Tests** accompany every change to `Rada.Core`, `Rada.Data`, `Rada.Pipeline`, `Rada.Api`, `Rada.Web` and `Rada.Mcp`. Test names read as sentences (`Missing_patronymic_gives_a_single_initial`). `Rada.Pipeline` has a public `Program` too, so test projects reference the API, the site and the MCP server under `extern alias` (`api::Program`, `web::Program`, `mcp::Program`).
- **MCP answers are a contract with Claude**: compact snake_case JSON, the same in the text block and in `structuredContent`, no output schema (Claude Code rejects a call whose structured content does not match it), at most 24 KB, paged with a cursor ([docs/en/mcp.md](docs/en/mcp.md) §4).
- **The plugin's skill is a contract with the server too**: it names every tool of the server and is written for `McpTerms.Contract`. A new or renamed tool, or a raised contract, changes the skill and the plugin's version in the same commit (`PluginTests` fail otherwise; [docs/en/plugin.md](docs/en/plugin.md) §6).
- **Prompt changes** (M3+) ship with a new evaluation report in `eval/reports/`.
- **Neutral by design:** no faction- or person-specific rules or prompts.

## Workflow

- **Work straight in `main`.** The project has one developer, so there are no feature branches and no pull requests.
  A branch is only for brainstorming or a throwaway experiment; what is kept from it lands on `main`.
- **Logical commits:** code with its tests in one commit; the docs and numbers that record a stage in a separate
  "record ..." commit. Messages in English, lower case, in the style of `git log --oneline`.
- **Push `main` at the end of a session**, once the build and all tests are green (`rada-verify`). Never force-push.
  CI runs on every push to `main`.
- **Documents describe `main`.** Never refer to a working branch in a document: once the branch is deleted, the
  reference is dead.

## Languages

- **Documentation is bilingual, and both languages are required.** English is the common language of developers;
  Ukrainian is the language of the project's audience. Every document exists twice, in language folders with the
  same tree and the same file names: `docs/en/<path>.md` in English and `docs/uk/<path>.md` in Ukrainian
  (`docs/en/progress.md` / `docs/uk/progress.md`, `docs/en/plans/mvp.md` / `docs/uk/plans/mvp.md`). Two files stay
  at the root, where tools look for them: `README.md`, whose Ukrainian version is `docs/uk/README.md`, and
  `AGENTS.md`, whose Ukrainian version is `docs/uk/agents.md`.
  - Both versions have the same sections with the same numbers, so a reference such as "progress §4" means the
    same in either language.
  - The first line of each file switches language: `**English** · [Українська](../uk/<path>.md)` and
    `[English](../en/<path>.md) · **Українська**`, with one more `../` for every folder below `en` or `uk`.
  - A change to one version is made to the other in the same commit. A document that exists in one language only
    is unfinished.
  - Links in an English document point to English documents, links in a Ukrainian document to Ukrainian ones.
  - Files that are not text in a language stay outside the language folders: `docs/images/`, `docs/v1-runs/`.
- **Generated reports are bilingual too:** `report`, `analysis-report` and `tools/bench-pages.cs` write the same
  file name under `en/` and `uk/` from the same numbers (`docs/{en,uk}/reports/`, `eval/reports/{en,uk}/`).
- **Data is never translated.** Quotes from transcripts and speeches, bill titles, faction names, the chair's
  phrases, the model's output and the model's prompts (`src/Rada.Analysis/Prompts/`, whose hash is part of every
  stored run) stay exactly as they are. An English document may add a translation in parentheses. In English prose,
  people's names are transliterated by the national standard (KMU 2010: Веніславський → Venislavskyi).
- **Code, identifiers, code comments, log messages and commit messages are in English only.** A comment may quote
  source data verbatim (a name, a bill number such as `5599-П3`, a phrase the code matches), but its own words are
  English.
- **The site's text** (`Rada.Web`) is Ukrainian: it is the product for its audience.
- **Agent-only instructions** (`CLAUDE.md`, `.claude/skills/`, the plugin's `plugins/*/skills/`) are in English only. `AGENTS.md` is read by people
  as well, so it has a Ukrainian version, `docs/uk/agents.md`.
- **Talk to the project owner in Ukrainian.**
