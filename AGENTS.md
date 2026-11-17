# AGENTS.md — AskAboutRada v3

Guidance for coding agents working in this repository. The design lives in [README.md](README.md); read the relevant section before changing a stage. The audit of v1 and the domain knowledge map are in [docs/analysis/](docs/analysis/).

## What this is

A build pipeline that stitches Verkhovna Rada transcripts (ParlaMint-UA, TEI XML) to official Rada open data (agenda chronology, roll-call votes, deputies, bills), then uses an LLM only to read speeches (arguments + stance), with every claim verified by code. Results are precomputed and served read-only.

## Layout

| Path | What |
|---|---|
| `src/Rada.Core` | Domain types and **pure** deterministic logic (no IO): name keys, bill numbers and search queries, deputy roster, faction history, person linking, transcript alignment, vote anchors and semantics, faction majority, debates and speech types; the page contract and builder (`Pages/`) |
| `src/Rada.Data` | SQL migrations (`Migrations/NNNN_name.sql`, embedded), the migrator, one store per stage (binary COPY, upserts); `Pages/PagesStore` is the API's read side |
| `src/Rada.Pipeline` | CLI with one command per stage; readers of ParlaMint TEI and Rada open data live in `Ingest/` |
| `src/Rada.Api` | Read-only minimal API: stored pages as they are, search, a deputy's votes, speeches, meta |
| `src/Rada.Web` | Blazor Web App, static SSR only (no interactivity, no script): renders the API's JSON |
| `src/Rada.AppHost` | Aspire: PostgreSQL 18 + pgvector, `api`, `web`; `pipeline` starts on demand |
| `src/Rada.ServiceDefaults` | OpenTelemetry, health checks, HTTP resilience |
| `tests/` | xUnit; `Rada.Pipeline.Tests`, `Rada.Api.Tests` and `Rada.Web.Tests` run on a database built from `tests/fixtures/` in Testcontainers PostgreSQL (needs Docker); `Rada.Testing` holds the shared container, fixtures and stage runner |
| `tests/fixtures/` | Two real plenary days around bill 5599 in the same layout as `data/` (rebuild with `make_fixtures.py`) |
| `tools/bench-pages.cs` | Times every page through the site and the API → `docs/reports/web-performance.md` |
| `tools/screenshots.cs` | Screenshots of site pages at phone and desktop width, light and dark, through the Edge or Chrome already installed (DevTools protocol, no packages); reports content wider than the screen |
| `eval/gold/` | Manual gold sets; templates come from `sample-gold` |
| `eval/review/` | A person's verdicts on the model's analysis (`export-review`), e.g. the M3 gate on 5599 |
| `eval/reports/` | Evaluation reports of analysis configurations (`analysis-report`); a prompt change ships with a new one |
| `docs/reports/` | Generated reports committed to git (`data-quality.md`) |
| `research/spikes/` | One-off Python scripts that produced the numbers in README.md — not production code |
| `data/` | Not in git: `parlamint/`, `rada/`, `manifest.json`, `review/*.csv` |

## Commands

```bash
dotnet build AskAboutRada.slnx
dotnet test AskAboutRada.slnx                    # integration tests start a pgvector container
aspire run                                       # or: dotnet run --project src/Rada.AppHost

# Pipeline (database commands need ConnectionStrings__rada; the AppHost passes it)
dotnet run --project src/Rada.Pipeline -- all    # every stage below, in order
#   fetch → migrate → ingest-parlamint → ingest-rada → link-persons → align → debates → materialize → report
dotnet run --project src/Rada.Pipeline -- ingest-parlamint --force   # reread unchanged files too
dotnet run --project src/Rada.Pipeline -- bill 5599 --out data/review/bill-5599.json   # one page, built from the database as it is
dotnet run --project src/Rada.Pipeline -- sample-gold                # eval/gold templates, never overwrites

# Speech analysis (M3, local Ollama, not part of `all`): calls, then the quotes checked again without calls
dotnet run --project src/Rada.Pipeline -- analyze --set m3 --runs 3 --temperature 0.7 --dry-run
dotnet run --project src/Rada.Pipeline -- analysis-report            # eval/reports/<date>-<commit>-<prompt>-<model>-t<T>.md, pages' configuration by default
dotnet run --project src/Rada.Pipeline -- export-review --bills 5599 # eval/review CSV for a person to judge, never overwrites

# Page speed: API and site in Release against the full database, then
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290

# Look at pages: 1280 and 390 px, light and dark (in Git Bash set MSYS_NO_PATHCONV=1, or /bills/… becomes a Windows path)
dotnet run tools/screenshots.cs -- --web http://localhost:5290 --out <dir> home=/ bill=/bills/5599 deputy=/deputies/325
```

## Rules

- **The LLM lives only in `Rada.Analysis`** (from milestone M3). Facts — votes, factions, dates, stages, reporters — come from data, never from a model.
- **Stages are idempotent.** Upsert by the sources' natural keys (`xml:id`, `rada_id`, `id_question`, `id_event`, `bill_id`); a rerun must not duplicate rows.
- **Never rewrite source text.** `segments.text` is what was said: the ParlaMint paragraph with inline stage directions ("(Шум у залі)") moved to `stage_notes` and whitespace collapsed, nothing else. Normalised forms go in separate columns.
- **Source data has errors; report, don't hide them.** Repairs and rejections go to CSVs in `data/review/` (e.g. `deputy_id_issues.csv`, `agenda_conflicts.csv`), counts go to the stage statistics in `pipeline_runs`.
- **Migrations are append-only.** Never edit an applied `NNNN_*.sql`; the migrator rejects changed checksums. Add a new file.
- **Times are Kyiv local time** in both sources; store them as `timestamp` (without time zone).
- **A faction at a moment comes from `faction_memberships`** (the deputies' transition statements), bounded by the mandate (`FactionTimeline`). Never from `vote_records.faction_code`: the portal regenerated the chronology with later membership, and the code is wrong for 13 % of votes before 2023-11.
- **Pages are a contract.** Their records live in `Rada.Core/Pages` and are shared by the pipeline, the API and the site; `materialize` stores them as `json`, the API serves them as they are. A change to a page record is a change to all three.
- **Index every column that references another table.** Replacing a sitting deletes rows; without an index on the referencing column each deleted row scans the whole referencing table.
- **`Sql.Command` parameters:** a lone `string[]` argument is spread into separate parameters; pass it as `(object)array`.
- **Package versions are central** in `Directory.Packages.props`; warnings are errors (`Directory.Build.props`), including NuGet vulnerability warnings.
- **Logging** uses `[LoggerMessage]` source-generated methods.
- **Tests** accompany every change to `Rada.Core`, `Rada.Data`, `Rada.Pipeline`, `Rada.Api` and `Rada.Web`. Test names read as sentences (`Missing_patronymic_gives_a_single_initial`). `Rada.Pipeline` has a public `Program` too, so test projects reference the API and the site under `extern alias` (`api::Program`, `web::Program`).
- **Prompt changes** (M3+) ship with a new evaluation report in `eval/reports/`.
- **Neutral by design:** no faction- or person-specific rules or prompts.
- Docs and user-facing text are in Ukrainian; code, identifiers and code comments are in English.
