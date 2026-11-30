**English** · [Українська](../uk/progress.md)

# State of work on AskAboutRada

> The handoff file between sessions. Updated 2026-11-30 (session 8): **the plugin for Claude** ([docs/en/plans/plugin.md](plans/plugin.md), the guide [docs/en/plugin.md](plugin.md)). From the owner's claude.ai document on turning an MCP connector into a plugin, the owner accepted the analysis and asked for the local part without the deployment. Done: the server's `check_answer` (the quotes and vote numbers of a draft answer against the transcript and the roll call; `data.contract` = 1 in every answer; `899f4e8`); the plugin `plugins/askaboutrada` with the skill `ask` and this repository as its marketplace (`.claude-plugin/marketplace.json`; `/plugin install askaboutrada --marketplace pflofif/AskAboutRada`), `PluginTests`, 17 cases for `claude plugin eval` (`39b8ee1`). Three eval runs against the local server ($10.78 in all, [reports/plugin-evals.md](reports/plugin-evals.md)): in the final one every deterministic grader passed (45/45); the 15 questions of the MCP plan took 37 data calls + 13 `check_answer` against 69 calls of the bare connector, $3.40 against $4.74; the LLM graders vary with the judge (11/17 default, 8/17 Sonnet) and are not yet a measure. Found and fixed in the skill: judging speeches, shortened `segment_id`, error reports not reaching the skill; open: a miscopied number of a deputy's summary, which `check_answer` does not cover. 548 tests. To build, the owner's `aspire run --launch-profile demo` was stopped and started again in the background (`aspire start --launch-profile demo`). Before that, 2026-11-29 (session 7): **S3, the manual review of 5599** (`eval/review/5599-speech-analysis-v2-qwen3-8b-t0.7.csv` filled in, committed in `0d350b4`). The owner went through rows 1–15 together with Claude and worked out the rules on them (`docs/en/manual-review.md`: the line between procedure and substance, a gross error judged by what the site shows, the rationale included, the tags `polarity`, `flip`, `def:procedure`, `def:cancel`, P1, P2, committee amendments); rows 16–54 were proposed by eight subagents and the owner decided the disputed points. Stance 43 / 54, `target` 49 / 54, **gross errors 14 / 54 (26 %)**, 8 of them in the cancellation debates; the M3 gate is not passed. 5599 is a dev set (v1 and v2 were tuned on it), so the honest number comes from a held-out sample (MVP S3b). Details and the candidates for code and v3 are in the M3 design §1. At 16:43 the same day the CSV was saved without its BOM and with LF instead of CRLF (most likely by an editor; same content, checked with `export-review --out` into a temporary folder); the verdicts were written in the pipeline's format, with the BOM. Before that, 2026-11-28 (session 6, night): **the MCP server for Claude** — the plan [docs/en/plans/mcp.md](plans/mcp.md), the server [docs/en/mcp.md](mcp.md). The user accepted the plan and every recommendation of its §14 and asked for the local part first, the deployment later. Done: `src/Rada.Mcp` with eleven tools over the stored pages (stateless Streamable HTTP on `/mcp`, `ModelContextProtocol.AspNetCore` 2.4.0; `Microsoft.Extensions.AI.Abstractions` 10.5.2 → 10.11.1), projections in `Rada.Core/Mcp`, reads in `Rada.Data/Mcp`, the guards of a public endpoint, the `mcp` resource of the AppHost on `http://localhost:5300/mcp` (the demo switch offers it the model's conclusions), `tools/mcp-smoke.cs`. Checked: 39 unit and 59 end-to-end tests; on the full database, 9,503 calls (every family, deputy and debate) with 0 errors and 0 answers over 24 KB; Claude Code asked the 15 questions of the plan with only this server connected ([reports/mcp-scenarios.md](reports/mcp-scenarios.md)). Claude Code rejected the first version's output schemas (`402bc96`), so the tools declare none; after question 6, `get_deputy_votes` sums up the votes against the faction majority on its first page (`227be26`; Claude Code still read every page to list each case). 520 tests. To build, the user's running `aspire run --launch-profile demo` was stopped (its database container is persistent and kept running) and started again at the end with the `mcp` resource. Not deployed: steps 3–5 of the plan wait for the user's word. Before that, the same day (session 5): the working branch was merged into `main` and deleted, and work now goes straight into `main` (§1, AGENTS.md "Workflow"); the documentation moved into language folders, `docs/en/` and `docs/uk/` (AGENTS.md "Languages"), and `report`, `analysis-report` and `tools/bench-pages.cs` write there; the README was shortened to the idea and the main points (111 lines), and its design sections became topic documents: [design](design.md), [data](data.md), [architecture](architecture.md), [algorithms](algorithms.md), [api](api.md), [evaluation](evaluation.md), [running](running.md), [roadmap](roadmap.md). 419 tests. Before that, 2026-11-27 (session 4): the MVP ([docs/en/plans/mvp.md](plans/mvp.md)), steps S1, S2 and S4–S7. The demo switch `aspire run --launch-profile demo` (the AppHost passes `Site__ShowModelConclusions=true` to `web`; the new `Rada.AppHost.Tests` checks it with Aspire.Hosting.Testing); «Добірка обговорень» ("A selection of debates") on the home page from the new `GET /api/analysed-bills` (21 families, 5599 first: 54 speeches read, 61 speeches, 33 votes); 20 screenshots in `docs/images/`; the first screen of the README for a new reader and `LICENSE` (MIT, the user's decision); the demo script [docs/en/demo.md](demo.md). With the user's consent the repository was pushed to GitHub: CI passed on its first run (1 min 26 s on `ubuntu-latest`). 416 tests. Left: S3 (the user's review of 5599, 0 of 54 rows) and S8 (a demo without the full data). Before that, the same day (session 3): the repeated workflows of the sessions became agent skills (`.claude/skills/rada-*`, guide in [docs/en/skills.md](skills.md)); the documentation became bilingual, in English and Ukrainian (AGENTS.md, "Languages"; `CLAUDE.md` added), and `report`, `analysis-report` and `tools/bench-pages.cs` now write both languages through `BilingualMarkdown` (the Ukrainian output is byte for byte the old one apart from the header and links; 410 tests). The goal is now an MVP, a proof of concept for an interview on bill 5599: [docs/en/plans/mvp.md](plans/mvp.md). Before that, updated 2026-11-16 (session 2): the code of M3 stage H — `analysis-report`, `export-review`, the «Аналіз промов» ("Speech analysis") section in `report`. A measurement of draft8 (v1 without «лише те, що сказано в абзаці з цитатою», "only what is said in the paragraph with the quote") against v1 on 94 speeches: rejected quotes 5.0 % → 2.1 %, the same labels — **accepted as prompt v2** (`speech-analysis.v2`, `PromptCatalog.Current`; 405 tests). The M3 set with v2 (k = 3, T = 0.7, 1,203 calls) was stopped at 587 at the user's request and finished on 2026-11-17: 0 % invalid, 4.3 % of quotes rejected (the ≤ 5 % gate passed); then `materialize`, the report `eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md`, the review CSV `eval/review/5599-…-t0.7.csv`, `report`. What remains is the user's manual review of 5599; numbers and defects are in M3 design §1. Earlier the same day: the move to .NET 11 and C# 15 (SDK 11.0.100, Microsoft packages 11.0.0, Aspire 13.6.5; two new analyzer errors fixed, CA2026 and CA1873; 390 tests pass, the AppHost serves the site on the full database); then `QuoteCheck` and `AnalysisCall` became C# 15 closed hierarchies (`closed`): `verify-quotes` on the full database gives the same rows to the byte, 395 tests. 2026-11-01: M3 stages D–G — analysis tables (migrations 0009, 0010), the `Rada.Analysis` project with its own Ollama client, the `analyze` and `verify-quotes` commands, the first real run on 5599, analysis on the pages and on the site behind a flag. 2026-10-31 (evening): M3 stages A–C — prompt v1 one edit at a time, the linking of speeches to amendments fixed and recomputed on the full data, the pure analysis logic in `Rada.Core/Analysis`. Earlier the same day: the user's decisions on M3 (local models only), a quick test of the second draft. 2026-10-25: visual check of the site, the vote stage from the title, the M3 plan and a measurement of the local model.
> Design: [design.md](design.md) and the topic docs next to it (data, architecture, algorithms, api, evaluation, running); roadmap: [roadmap.md](roadmap.md); rules for agents: [AGENTS.md](../../AGENTS.md); skills for repeated tasks (status, build, database, site, model runs, prompt, session handoff): [docs/en/skills.md](skills.md); the v1 audit and the knowledge map: [docs/analysis/](analysis/); current quality numbers: [docs/en/reports/data-quality.md](reports/data-quality.md); page speed: [docs/en/reports/web-performance.md](reports/web-performance.md).
> At the end of every session, update this file in both languages (`docs/en/progress.md` and `docs/uk/progress.md`): what was done, what was measured, what comes next.

---

## 1. Goal and agreements

- **Goal:** a personal project and a portfolio piece (the coursework on v1 has already been submitted). No academic constraints — the best product: correctness, verifiability, measurable quality, a good demo.
- **Stack:** hybrid.
  - Product: .NET 11 + Aspire 13.
  - Evaluation and experiments: a separate Python module in `eval/` (arrives at M4).
- **LLM (from M3), decision of 2026-10-31:** **local models only, through Ollama, $0** — this is a pet project, and the user does not want to spend money. There is no cloud provider (the `IChatClient` abstraction stays for the future). Claude in a Claude Code session is a development assistant (code, prompt debugging, error analysis, reading small samples as a reference point), not an analyzer in the pipeline; individual model answers are not to be edited by hand, and a person labels the gold set.
- **Data:**
  - ParlaMint-UA 4.0.1 is stored locally in `data/parlamint/`;
  - Rada open data is downloaded by `fetch` into `data/rada/` (from M2 also `mps/mps-trans_fr.csv`).
- **Language** (decided 2026-11-27, AGENTS.md "Languages"): talk to the user in Ukrainian; every document exists in English (`docs/en/`) and Ukrainian (`docs/uk/`) with the same tree, file names and sections, both changed in the same commit, generated reports included; code, identifiers, code comments and commit messages in English only; data (speech quotes, bill titles, prompts) is never translated.
- **The workflow the user expects:**
  - start with a plan, implement after approval;
  - escalate questions that really belong to the user, with a recommendation;
  - work in logical commits straight on `main` (since 2026-11-28: one developer, so no feature branches and no pull requests; a branch only for brainstorming);
  - check every assumption about the data with a query, report with numbers, including what did not work.
- **Commits:**
  - messages in English, starting with a lower-case letter, in the style of the repository's history;
  - at the end, the trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- **Push `main` at the end of a session once the build and all tests are green** (the user's decision of 2026-11-28); never force-push. The repository is github.com/pflofif/AskAboutRada, public. The tag `v1-prototype` stays local; the docs cite its commit, `a3ecffd`.
- **Local data first.** Go to the network only for what is not available locally, and explain why.
- **The user's decisions at M2** (all as recommended):
  - the faction on a date comes from the transition statements (`mps-trans_fr.csv`);
  - the metric «не так, як більшість фракції» ("not the way the faction majority voted"): "for" versus "not for" among those present, a majority is more than half, excluding non-affiliated deputies, ties and factions with fewer than 5 present; computed separately for all votes and for decisive ones;
  - the deputy page: totals and the most recent divergences, the full list of votes paged through the API;
  - a speech page with the full text — yes;
  - static export — not now, at M7.

## 2. State of git and the environment

| What | State |
|---|---|
| Branch | `main`, the only one since 2026-11-28; the work since v1: `git log --oneline a3ecffd..main`. CI (`.github/workflows/ci.yml`, `ubuntu-latest`, on every push to `main`) is green from its first run |
| Tag | `v1-prototype` → `a3ecffd` (the last v1 commit) |
| Stash | `stash@{0}`: the user's uncommitted edits from v1 (comments removed in three files). Do not delete without the user's consent |
| .NET | SDK 11.0.100 (`global.json`, `rollForward: latestFeature`), ASP.NET Core runtime 11.0.0; C# 15. Since 2026-11-16, before that SDK 10.0.101 |
| Aspire | packages 13.6.5; the CLI on the machine is 13.6.4 |
| Docker | running |
| PostgreSQL with the full data | container `postgres-1098126b` (`pgvector/pgvector:pg18`, created by the AppHost), volume `askaboutrada-postgres-data`, database `rada`, 2.1 GB. Migrations 0001–0010 (0009 — analysis tables, 0010 — analyses for speech pages, 2026-11-01), the whole pipeline has been run, pages built on 2026-11-17 with the analyses of the M3 set: prompt 2.0.0, `qwen3:8b`, T = 0.7, k = 3, 401 speeches on 21 bills (a query of 2026-11-28; this row said T = 0 before) |
| Other volumes | `askaboutrada_postgres_data`, `askaboutrada_redis_data` are left over from v1's docker-compose — do not touch |
| Ollama on the host | 0.20.0: `bge-m3`, `qwen3:8b`, `gemma4:e4b` and others. After the laptop sleeps, the model runner hangs (GPU empty, requests get no answer) — stop the `ollama.exe runner …` process, the server will start a new one. On 2026-10-31 other programs (the League of Legends client, Riot Vanguard, Overwolf, Edge WebView) held ≈ 750 MiB of VRAM: `qwen3:8b` was only 76–78 % in VRAM, 11–15 tokens/s instead of 27.5. Do not close other programs' processes without the user's consent |
| Browser for screenshots | Edge 155 (`C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe`); Playwright is not needed |
| Uncommitted | Nothing (2026-11-30). Session 7's review of 5599 was committed in `0d350b4`. `plugins/askaboutrada/evals/results/` (the eval runs) is not in git |
| Python | system 3.11 with `lxml` — for `research/spikes/` and `tests/fixtures/make_fixtures.py`. `.venv/` holds `uv` |
| Large local files | `backup_rada.sql` (7.1 GB, the v1 dump, in `.gitignore`) — delete when the user agrees; `.env` from v1 |

**Connection string for the database in the container** (the port is random, Aspire generates the password):

```bash
N=postgres-1098126b
PW=$(docker exec $N printenv POSTGRES_PASSWORD)
PORT=$(docker port $N 5432 | head -1 | awk -F: '{print $NF}')
export ConnectionStrings__rada="Host=localhost;Port=$PORT;Database=rada;Username=postgres;Password=$PW;Command Timeout=600"
dotnet run --project src/Rada.Pipeline -- report
```

If the container is stopped: `docker start postgres-1098126b` or `aspire run`. Through the AppHost, the site is at `http://localhost:5290`, the API at `http://localhost:5280`.

**The API and the site on their own, in Release** (this is how speed was measured):

```bash
# with the same ConnectionStrings__rada
(cd src/Rada.Api && ASPNETCORE_URLS=http://localhost:5280 dotnet bin/Release/net11.0/Rada.Api.dll)
(cd src/Rada.Web && ASPNETCORE_URLS=http://localhost:5290 Api__BaseUrl=http://localhost:5280 dotnet bin/Release/net11.0/Rada.Web.dll)
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290
```

## 3. What has been built (M0–M2)

### Solution

| Project | What is inside |
|---|---|
| `Rada.Core` | Pure logic without input/output: `ShortNameKey`, `BillNumber`, `BillQuery`, `DeputyRoster`, `FactionHistory`, `FactionTimeline`, `FactionNames`, `PersonLinker`, `TranscriptAligner`, `VoteAnchors`, `VoteSemantics`, `FactionMajority`, `DebateBuilder`; the page contract and `PageBuilder`, `DeputyVoteAggregator` (`Pages/`); speech analysis without the model (`Analysis/`, M3): `QuoteNormalizer`, `QuoteVerifier`, `SpeakerMask`, `StanceTally`, `AnalysisInput`, `SpeechAnalysisOutput`, `OutputValidator`, `AnalysisScope`, `SpeechVerdicts`; the MCP answers (`Mcp/`): records, `McpJson`, `McpTerms` (`for_means`, stage names, the faction majority in words), `McpBudget` and `McpCursor`, projections of bills, votes, deputies, speeches, the model's conclusions and coverage |
| `Rada.Data` | SQL migrations 0001–0010, `Migrator`, one store per stage; `MaterializeStore` (writes pages), `PagesStore` (reads them for the API), `AnalysisStore` (speech queue, runs, stances and arguments), `Mcp/McpStore` (the roll call of a vote, a deputy's votes on a bill, paragraphs, a registered bill without a page, coverage) |
| `Rada.Analysis` | The only place with an LLM (from M3): prompts v1 and v2 (current) and the output schema — embedded files in `Prompts/`; `PromptCatalog` (version, SHA-256, `Current`), `AnalysisSettings`, `SpeechAnalyzer` (a call, one repair attempt), `OllamaChatClient` (its own `IChatClient` over `/api/chat`) |
| `Rada.Pipeline` | CLI on System.CommandLine; TEI and JSON / CSV readers in `Ingest/`; the stages, including `materialize`, `analyze` and `verify-quotes`; reports |
| `Rada.Api` | Minimal APIs, read only: pages as they are (ETag — the build time), search, the analysed families (`analysed-bills`), a deputy's votes, a speech, `meta`, OpenAPI in Development |
| `Rada.Web` | Blazor Web App, static SSR only: home page with search and the showcase «Добірка обговорень» (kept 10 minutes in the site cache), bill, a separate debate, deputy, the deputy's votes, speech, «Про дані» ("About the data"), 404; the model's conclusions (stance, arguments, `<mark>` on quotes) — only with `Site:ShowModelConclusions` |
| `Rada.Mcp` | The MCP server for Claude, read-only: twelve tools (`Tools/`; `check_answer` since 2026-11-30), the same compact JSON in the text block and `structuredContent`, no output schema, server instructions, guards (`McpGuards`: limits, `Origin`, body size, timeout, probes), the read-only database session; `Mcp:ServeModelConclusions` off by default ([docs/en/mcp.md](mcp.md)) |
| `Rada.AppHost` | PostgreSQL 18 + pgvector, `api`, `web`, `mcp` (http://localhost:5300/mcp); `pipeline` — with the Start button; the launch profile `demo` (`Demo=true`) passes `Site__ShowModelConclusions=true` to `web` and `Mcp__ServeModelConclusions=true` to `mcp` |
| `Rada.ServiceDefaults` | The Aspire template (OpenTelemetry, health checks, resilience) |
| `tests/` | 290 core + 89 pipeline + 32 analysis + 22 API + 39 site + 70 MCP + 6 AppHost = **548**, all pass (2026-11-30, locally). `Rada.Testing` — the shared container, fixtures and running the stages on them; `Rada.AppHost.Tests` — the AppHost's application model, built without starting anything |
| `tools/bench-pages.cs` | The speed of every page → `docs/en/reports/web-performance.md` |
| `tools/mcp-smoke.cs` | Calls an MCP server the way Claude would and measures every answer; fails over 24 KB |
| `tools/screenshots.cs` | Screenshots of pages (1280 / 390 px, light / dark theme) through Edge and the DevTools Protocol; reports content wider than the screen |

### Pipeline stages (`dotnet run --project src/Rada.Pipeline -- <command>`)

`all` = `fetch` → `migrate` → `ingest-parlamint` → `ingest-rada` → `link-persons` → `align` → `debates` → `materialize` → `report`. Separately: `bill <number> [--out]`, `sample-gold`, `--force` for ingest; speech analysis (M3, not part of `all`, occupies the GPU for hours) — `analyze --bills 5599 | --set m3 | --all [--runs 3 --temperature 0.7] [--max-calls N] [--max-minutes N] [--dry-run]`, after which `verify-quotes` runs by itself (M3 design §10); without calls — `analysis-report` (a configuration report in `eval/reports/`) and `export-review [--bills 5599]` (a CSV for review in `eval/review/`), both for the pages' configuration by default, otherwise `--model`, `--temperature`.

| Stage | Result on the full data | Time |
|---|---|---|
| `fetch` | 20 files, the manifest; a repeat run downloads nothing (ETag / Last-Modified) | 15 s |
| `ingest-parlamint --force` | 433 sittings, 93,633 utterances, 318,643 paragraphs, 12,515 stage directions, 2,617 persons | 71 s |
| `ingest-rada --force` | 471 voting IDs, 1,094 faction memberships, 16,062 agenda questions (+14 stubs), 513 chronology files (510 days with events), 22,666 votes, 9.37 million roll-call records, 12,610 bills | 232 s |
| Repeat ingest without changes | rereads nothing | 12–16 s |
| `link-persons` | 453 persons → 459 IDs (6 female deputies have two IDs each), 0 conflicts | 4 s |
| `align` | 281 days with a chronology; 98.3 % of deputies' utterances directly, the rest `fill`; 16,192 of 16,647 «За-NNN» (the chair's "For: NNN" result announcements) anchored (97.3 %) | 26 s |
| `debates` | 22,390 votes classified (the stage of a vote on a bill comes from the title after the number; 4 without a stage); 6,650 debates, 27,775 speeches (8,127 on amendments); 146 speeches on an amendment name only other numbers → `amendment_mentions.csv` | 32 s |
| `materialize` | 188,064 rows of the breakdown by faction; 3,308 bill pages (70 MB, the largest, 2178, is 3.5 MB); 465 deputy pages (26 MB, the largest 385 KB); speech analyses of the `Analysis:Pages` configuration (since 2026-11-17: prompt 2.0.0, T = 0.7, k = 3 — 401) | 15–30 s |
| `analyze --bills 5599` | 54 / 54 valid, 1.4 % of quotes rejected, ≈ 30 min (the model 85 % in VRAM); the model's input matched the spike byte for byte in 35 of 40 unchanged speeches; a rerun makes 0 calls | 30 min |
| `report` | `docs/en/reports/data-quality.md` | 6 s |
| `bill 5599` | the family page from the database as it is | 3 s |
| `analyze --dry-run` | 5599 — 54 calls; the M3 set at k = 3 — 1,203 (≈ 6.7 h if the model is fully in VRAM); everything — 19,135 at k = 1 (≈ 4.4 days), 57 speeches over 1,500 words are not sent | 3–10 s |
| `analysis-report --temperature 0` | the configuration report for 5599 at T = 0 (2026-11-16, in the scratchpad, not committed): 0 % invalid, 1.4 % rejected; the stance agrees with the speaker's own vote in `CANCEL` in 13 % when read as a stance on the resolution and 87 % when read as a stance on the law (spike: 11 % and 89 %) | 2 s |
| `export-review --temperature 0` | a CSV of the 54 speeches on 5599, 34 columns | 2 s |

**Check on 5599** (`data/review/bill-5599.json`, the site shows the same page):
- 2021-07-01, R1: 8 speeches (reporter Maliuska — «не депутат на дату» ("not a deputy on the date"), co-reporter Zavitnevych — «Слуга народу» (Servant of the People)) and 4 votes, «за основу» ("as a basis", i.e. first reading) 275/39. All 44 OPZZh deputies are absent (previously they would have been shown as «Платформа за життя та мир», "Platform for Life and Peace");
- 2021-09-23, R2: 13 amendments and «в цілому» ("as a whole") 279/54; all 13 speeches of reporter Venislavskyi are linked to the amendments he presents (before 2026-10-31 — 11, each to the previous one);
- 2021-10-19: 12 resolutions cancelling the decision, all rejected (67–86 for).

**Speed** (`docs/en/reports/web-performance.md`, the API and the site in Release, database cache warm; measured again on 2026-11-27, before that 2026-10-24):
- 1,618 bill pages with speeches: 0 slower than 300 ms, p50 — 3 ms, p99 — 12 ms, the slowest (2194) — 65 ms (2026-10-24: 2 / 14 / 68 ms); with votes only, the slowest (13435) — 77 ms;
- a deputy's votes — p50 20 ms, the slowest 75 ms (the API alone up to 132 ms);
- search — up to 219 ms (one cold query of seven; 134 ms before);
- the home page with the showcase: `/api/analysed-bills` 26 ms, the page 25–40 ms (the list from the site cache);
- the first request to a freshly started site — about 3 s (JIT); the report's 89 ms for `/` came after a warm-up request.

### How M2 was checked (and what was not)

M2 did not need an LLM and never called one: all facts come from the data, and deterministic code stitches them together.

**Checked:**
- 146 unit tests of the pure logic on real cases (Boiko, Maliuska, Riabukha → Skrypka, 5599).
- 97 integration tests on PostgreSQL 18 in Docker (Testcontainers). All the stages build the database from the fixtures:
  - the pipeline;
  - the API (200, 404, 304, search, pagination);
  - the site end to end (database → API → HTML).
- On the full data:
  - the 5599 page reconciled with the M1 manual trace;
  - every assumption about the data checked with an SQL query (for example, factions — 846 of 846 records on the only day that was not regenerated);
  - the benchmark requested every page: 9,900 requests, all 200;
  - the AppHost was started, and the site opens through it.

**Visual check (2026-10-25):** `tools/screenshots.cs`, 9 pages × 1280 / 390 px × light / dark theme. Found and fixed:
- the site, started from `bin/` outside Development (as for the benchmark), served the browser an **empty** `app.css` (`200`, 0 bytes for a request with gzip) — all pages without styles. Now `UseStaticWebAssets()`; a test reproduces the browser's request;
- pages that call `NotFound()` themselves were rendered without the layout (no header, no search);
- at 390 px tables spread out to 798 px; on a phone the breakdown by faction hid «Не гол.» ("Did not vote") and «Відс.» ("Absent") (the selector also caught the nested table) — now tables turn into one block per row, overflow 0;
- «№ 14282ухвалення» (number run into "adoption"), «84 словаПроти» ("84 words" run into "Against"), «№» detached from the number, «5599-П1» broken at the hyphen, two identical «Стенограма засідання ↗» ("Sitting transcript ↗") for one day, «0 виступів» ("0 speeches") on the home page for every bill after 2023-11.

**Not checked:**
- the content of every page on the full data (the benchmark looks only at status and time);
- CI.

### Reports for manual review (`data/review/`, not in git)

- `agenda_conflicts.csv` — 5 rows;
- `amendment_mentions.csv` — 146: the speech is linked to one amendment but names only others (since 2026-10-31);
- `deputy_id_issues.csv` — 2: Kovalenko A. M.;
- `faction_code_mismatches.csv` — 520: the faction code in the roll-call results ≠ the official membership (per deputy and pair of factions);
- `faction_membership_issues.csv` — 0;
- `person_link_conflicts.csv` — 0;
- `unresolved_speakers.csv` — 0;
- `unaligned_utterances.csv` — 593;
- `unknown_vote_kinds.csv` — 1,075;
- `bill-5599.json`.

Dates in all CSVs are now in ISO 8601 format (previously `07/01/2021`).

## 4. Data quirks (all already handled in the code)

1. **The TEI has no agenda markup.** Only 32 % of the chair's announcements mention the bill number. The split comes from the Rada chronology: «виступ» ("speech") events with an exact time (`type_event` 8).
2. **A question can be visited several times a day** (the main and alternative bills are considered together). The order of events is numbered within the day, not within the question.
3. **Bill family:** `N`, `N-1` (alternative), `N-д` (revised), `N/П`, `N-П3`, `N-д-П2` (resolutions), `1182-1-д` (revised alternative), `11416-д-1` (alternative to the revised one). The role is set by the last component of the suffix.
4. **The vote code list:** 0 — absent, 1 — for, 2 — against, 3 — abstained, 4 — did not vote, 5 — present (registration). Event type 3 is «відкрите голосування» ("open vote") without roll-call results.
5. **Female deputies who changed their surname have two `id_mp`** (`rada_id` "134|450"; Riabukha → Skrypka). The two IDs never occur in the same vote; a shared `portal_id` groups them, the same way ParlaMint does. The deputy page lives under the newer (larger) ID.
6. **In `mps09`, Kovalenko A. M. is given someone else's ID** 467 (it belongs to Sirko Yu. L.). That link is rejected, and her real ID 234 is restored by full name (`DeputyRoster`).
7. **The agenda is a plan.** 192 IDs repeat, 4 of them with different content. 14 chronology questions are missing from the agenda list; stubs titled `(питання відсутнє в довіднику порядку денного)` ("question missing from the agenda list") are inserted for them.
8. **Encoding:** some chronology days are in cp1251; in one day (2021-12-23) the event types are written as strings. This is the only file the portal did not regenerate (see item 16).
9. **Inline stage directions in paragraphs** (`<vocal>`, `<kinesic>`, `<gap>`, `<note>`) do not go into `segments.text`; they go into `stage_notes` with `segment_id`.
10. **Name variants:** 10 ParlaMint persons changed their name (`persName` with `from` / `to`); for 20 persons only the year of birth is known. .NET treats the apostrophe U+02BC as a letter (`char.IsLetter`).
11. **Spelling:** since the end of 2023, vote titles spell «проєкт» ("draft", current orthography); it is normalised to «проект».
12. **The stage of a vote on a bill is named by the roll-call vote title, after the number:** «(№5599) - за основу» ("as a basis"), «у другому читанні та в цілому» ("in second reading and as a whole"), «повернення на доопрацювання …» ("return for revision …", −1), «направлення на повторне перше читання» ("sending to a repeated first reading", 0). Before 2026-10-25 the rules took the stage from the chair's phrase, and without one, `adoption` (+1): 933 votes after 2023-11 had an unknown stage, and 31 returns and 48 repeated readings counted as adoption. The chair's phrase can be imprecise — it may mention another stage too («комітет пропонує за основу і в цілому… ставлю за основу», "the committee proposes as a basis and as a whole… I put it to a vote as a basis"): it disagrees with the title in 179 of 3,090 votes, and in the cases examined the title is right. Now the title comes first, and the chair and `bill_passings` are fallbacks; 4 votes are left without a stage (`№9478-П… - в цілому`, the number without parentheses).
13. **Resolution cancelling a decision:** a «за» ("for") vote means "against the law" (polarity −1), and the target is the main bill of the family.
14. **Some ministers had voting IDs:** Maliuska was elected a deputy in 2019; the mandate ended on the day of the appointment as minister.
15. **The reporters of a group considered jointly are recorded on only one of the questions.** So reporters have to be looked for within the family, but only among questions of the same day and those scheduled no more than 14 days before it.
16. **The faction code in the roll-call results is the membership at the time the file was generated,** not at the time of the vote. The portal regenerated the chronology in 2024–2026. Before 2023-11 the code is wrong for 13.3 % of roll-call records (924 thousand; 126 deputies), after that for 0.4 %. The file of 2021-12-23, which was not regenerated, matches the official membership on 846 of 846 records. The flat `plenary_vote_results-skl9.tsv` also has the current factions, and the ParlaMint affiliations have gaps (1.8 % of deputy-days). The source of truth is `mps-trans_fr.csv`: memberships to the second, and the full names match all 471 IDs unambiguously.
17. **The last membership in `mps-trans_fr.csv` is never closed,** even after the mandate ends. `FactionTimeline` bounds the faction by the mandate (`deputies.date_end` is the last day of the mandate: 24 deputies voted on that day, nobody after it).
18. **Before the factions were formed on 29.08.2019 (≈ 13:49), everyone was officially non-affiliated.** Hence 392 deputies disagree with the codes in the first 4 votes of the convocation. This is not an error.
19. **The bill register on the portal is frozen:** `bills_main` and `bills_passings` have `Last-Modified` 2025-01-03. 422 families considered later have no card — the title is taken from the agenda. One row has `current_phase_date = 9020-09-29`.
20. **`vote_event_id` grows with the time of the vote** (0 inversions over 22,665 pairs). The pagination of a deputy's votes relies on this.
21. **Links from the sources:** the bill card is `bills_main.url` (`http://w1.c1.rada.gov.ua/pls/zweb2/webproc4_1?pf3511=<bill_id>`), the deputy page is `mps09.anketa_url`. Both are stored as they are, not composed from IDs.
22. **On amendments, the chair often names the number without the word «правка» ("amendment"):** announces the result of one and gives the floor on the next by a bare number («За-54 Рішення не прийнято. 1464, Василь Іванович», "For: 54. The decision is not adopted. 1464, Vasyl Ivanovych"; «Колтунович, 3054»), lists amendments whose authors «не наполягають» ("do not insist") («Правка номер 9, Василенко. Не наполягає. 14-а, Умєров», "Amendment number 9, Vasylenko. Does not insist. 14-a, Umierov"), and the committee's reporter presents the next "decisive" amendment before the chair names it. So the number the chair named is used only if the vote on that amendment is still ahead (or is not anchored in the text); otherwise the speech is about the amendment voted on next. Before the fix (2026-10-31), 991 speeches were linked to an amendment that had already been voted on.

## 5. Engineering pitfalls we have already hit

- **Warnings are errors,** including NuGet vulnerabilities.
  - The template versions of Aspire 13.1 and OpenTelemetry 1.14 have vulnerabilities, so they were raised to 13.6.4 and 1.20.1.
  - `Microsoft.AspNetCore.OpenApi` 10.0.8 pulls in `Microsoft.OpenApi` 2.0.0 with a high-severity vulnerability (GHSA-v5pm-xwqc-g5wc), so 10.0.13 is used. The same goes for `Mvc.Testing`.
- **Analyzers** (`AnalysisLevel latest-recommended`) often trigger CA1707 (disabled for `tests/`), CA1711, CA1068, CA1826, CA1848 (logging only through `[LoggerMessage]`), CA1720 (`Short` in a method name), CA1870 (`SearchValues`), CA1861. In tests — xUnit2013.
- **ASPIRE010** is suppressed deliberately. **EXTEXP0001** (`RemoveAllResilienceHandlers`) is suppressed locally: the standard resilience policy (10 s per attempt) is not enough to download the 15 MB chronology archive.
- **`WithDataVolume()` for the `pgvector:pg18` image** mounts `/var/lib/postgresql/data`, and PostgreSQL 18 rejects that. An explicit `WithVolume(..., "/var/lib/postgresql")` is needed.
- **The AppHost's `http` profile** needs `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true` (added).
- **C# 15: "a status + data that depend on it" is a closed hierarchy (`closed record`), not a union.** `QuoteCheck` (exact, snapped, rejected quote) and `AnalysisCall` (ok, invalid, error) are built this way. Checked on SDK 11.0.100: both options give an exhaustive `switch` without `_` (CS8509 for a missing case), but a union is a `struct`, and `QuoteCheck x = default;` compiles without a warning and fails on the `switch` at run time (`SwitchExpressionException`), whereas with `closed` it is CS8600; the shared fields (the paragraph and the offsets of an exact and a snapped quote) are described in `closed` by one intermediate `KeptQuote`, whereas in a union each would have to be extracted with its own `switch`; `==` does not compile for a union (CS0019). Unions are for foreign or unrelated types.
- **`Sql.Command(..., params object?[])`:** a lone `string[]` is spread into separate parameters (and in C# 14 this applies even to `params ReadOnlySpan<object?>`). Pass such an array as `(object)array`.
- **An extra parameter in a query** gives `42P18: could not determine data type of parameter $1`. Pass parameters only to the queries that use them.
- **Binary COPY into `json`** uses `NpgsqlDbType.Json` (`jsonb` needs a version byte).
- **Indexes on all columns that reference other tables.** Without them, replacing a sitting took hours (migration 0004).
- **A deputy's roll-call records lie one per heap page.** The query for a deputy's votes read 24 thousand pages, hence a covering index with `INCLUDE (choice)` (0008).
- **A wrong row-count estimate** (`ANY(p.rada_ids)` with a join) switched on JIT. The API's connections have `-c jit=off`, and the ID array is passed as a parameter.
- **Do not edit applied migrations** — `Migrator` checks the checksums. A new change is a new file.
- **`.gitignore`:** `/data/` is anchored to the root, because on Windows git ignores case and without it hid `tests/**/Data/`.
- **Tests do not write into the source tree.** The reports folder is passed to the stage; tests pass a temporary one. A manual CLI run on the fixtures — only on a copy in the scratchpad: otherwise `data/review` appears in `tests/fixtures/`.
- **`Rada.Pipeline` has a public `Program` too.** ASP.NET Core 10 makes it public through the framework reference in ServiceDefaults. So the test projects reference the API and the site through `extern alias` (`api::Program`, `web::Program`).
- **Blazor (static SSR, since .NET 10):**
  - A component that sets 404 itself gets an empty body. Hence `NavigationManager.NotFound()` + `Router NotFoundPage` + `UseStatusCodePagesWithReExecute("/not-found")`, and `NotFound.razor` explains what is missing based on the original path (`IStatusCodeReExecuteFeature`).
  - The default `HtmlEncoder` writes Cyrillic as `&#x41F;` (HTML twice as large), and `WebEncoderOptions` does not reach Razor components. Hence `HtmlEncoder.Create(UnicodeRanges.All)` is registered.
  - With `<base href="/">` a `#anchor` link leads to the home page, so anchors use the full path.
  - The catch-all `{*Number}` receives `%2F` undecoded (`5599%2FП`), so `Uri.UnescapeDataString` is needed.
- **Page size:** 2178 on one page is 9 MB of HTML. So for families with more than 150 votes or speeches each debate is a separate page, and the site keeps parsed pages of 512 KB and more in memory for 10 minutes (8 families).
- **Claude Code tools on this machine:**
  - Bash has a 10 min limit per command, so long runs (`--force`, the full `all`) go in the background with a log in the scratchpad;
  - in PowerShell `"$c:"` breaks the string, so bash is better for loops;
  - `sed` with backslashes in Windows paths (`..\\Rada.Api\\…`) silently does nothing — edit csproj files with Edit / Write;
  - `dotnet run file.cs` caches the build of references — use `--no-cache`;
  - do not build Release while `Rada.Api.dll` / `Rada.Web.dll` are running: stop them with `Get-CimInstance Win32_Process | Where CommandLine -like '*Rada.Web.dll*' | Stop-Process`. A stopped background process returns 255 — this is expected;
  - build nothing during measurements;
  - a heredoc with nested quotes in bash is unreliable — put edit scripts in a file in the scratchpad instead.
- **The site outside Development:** `MapStaticAssets` serves `wwwroot` only from the published output; from `bin/`, without the static web assets manifest, the browser got empty CSS. Fixed with `UseStaticWebAssets()`. The compressed CSS is produced during `build`, so after editing `app.css` the site must be **rebuilt**, not just restarted.
- **The Blazor router renders `NotFoundPage` without `DefaultLayout`** — `NotFound.razor` has an explicit `@layout MainLayout`.
- **Git Bash rewrites arguments that start with `/`** into Windows paths (`/bills/5599` → `C:/Program Files/Git/bills/5599`): for `tools/screenshots.cs` use `MSYS_NO_PATHCONV=1`.
- **The Claude Code Bash tool decodes escape sequences in a heredoc** (`\n`, `\u00A0`): a real line break or an invisible NBSP ends up in the file. Make edits with escape sequences through Edit or a script that builds the backslash from `chr(92)`.
- **Ollama on a 6 GB GPU:** `qwen3:8b` with `num_ctx` 4096 fits entirely (≈ 27.5 tokens/s); with 8192 only 84 % is in VRAM (≈ 14 tokens/s). Run long jobs with `SetThreadExecutionState` (the script does this), otherwise the laptop goes to sleep, and after sleep the runner hangs.
- **A background run only through `run_in_background`.** `&` in an ordinary Bash command keeps the process alive, but there is no notification when it finishes.
- **When the model is partly on the CPU (VRAM taken), builds and tests compete with it:** during `dotnet test` the speed dropped to ≈ 11 tokens/s. Do not compare the timings of such runs with the 2026-10-25 measurement.
- **The spike sample depends on `debates`:** `speech_id` contains the amendment number, so after the linking changes the same id may mean a different text. Compare a quick test only on a sample exported from the same database state as Claude's reading.
- **CLI argument parsing is not covered by tests** (the commands are in the top-level `Program.cs`). In System.CommandLine 2.0, a **command** validator sees `default(T)` for an option given no value, not `DefaultValueFactory`: `--runs` looked like 0 by default. Check an option's value with the option's own validator; after a CLI change, go through `--dry-run` by hand.
- **Check every assumption about the data with a query to the data.** At M2 this is how the wrong faction codes, the frozen bill register and memberships open after the mandate were found; at M3, the vote stage in the title.
- **The first full test run of a session can fail on a cold Docker.** On 2026-11-27 the first `dotnet test` of the solution failed 21 of 37 site tests (3 min instead of 11 s); the rerun passed 410 of 410. The error text was not kept: rerun once with `--logger trx --results-directory <scratchpad>` to see it.
- **Aspire 13.6 made `GetEnvironmentVariableValuesAsync` obsolete** (CS0618, an error here). To read a resource's environment in a test: `ExecutionConfigurationBuilder.Create(resource).WithEnvironmentVariablesConfig().BuildAsync(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish), NullLogger.Instance, ct)`.

## 6. Known limitations and technical debt

- **The home page shows the 20 most recent bills** — after 2023-11 these are «лише голосування» ("votes only"). **Closed 2026-11-27 (MVP S2):** above them, «Добірка обговорень» ("A selection of debates") lists the 21 families the model read, 5599 first (`/api/analysed-bills`).
- **4 votes without a stage** (`№9478-П… - в цілому`) — apparently resolutions to cancel without the word «скасування» ("cancellation") in the title; we do not guess the polarity.
- **The linking of speeches to amendments is fixed** (2026-10-31, §4 item 22), but it cannot be checked everywhere: 1,261 of the 8,127 amendment speeches name a number in the text; 146 of them name only other numbers — `amendment_mentions.csv`, which nobody has reviewed yet. A known wrong case: an author speaks on her own amendment, which was never voted on — the speech goes to the next amendment.
- **1,033 "amendment speeches" are shorter than 25 words** («Івченко.», «Так, прошу підтримати.» — "Yes, please support it."): the `amendment` type takes precedence over `procedural`. They count as substantive (20,285); `analyze` should filter them out (M3 plan, stage F).
- **The rule "`target ≠ bill` → no stance"** (`StanceTally`) can lose explicit stances: the model sometimes calls «скасувати закон через порушення Регламенту» ("cancel the law because the Rules of Procedure were violated") `procedure`. Measure on G2 (M4).

- **The G1, G4, G2b labelling is not done yet.** The templates are in `eval/gold/` (300 / 320 / 210 rows), the instructions in `docs/en/gold-sets.md`. A person labels: the model must not make its own gold set. When the labelling arrives, add a command that computes the metrics (C# `score-gold` or Python in `eval/`) with output to `data-quality.md`.
- **Nobody has looked for a fresher bill dataset:** the portal may have an updated one instead of the frozen `bills_main-skl9`.
- **Pages without LLM fields and without mentions outside a debate** (`mentions`) — that is M3–M5.
- **No pages for guests** (ministers and others): on bill pages they are marked «гість» ("guest"). Deputies' photos are not shown: whether to take them from `static.rada.gov.ua` is not decided yet.
- **The API serves page 2178 whole (3.4 MB),** and the site caches large parsed pages. When the pages grow at M3 (arguments, stances), it is worth adding an endpoint for a single debate and materializing large families in parts.
- **The site cache is 10 minutes:** after pages are rebuilt, the 8 largest families can be stale for up to 10 minutes.
- **ETag:** the API reads the page from the database even for a 304 response; it could compare `built_at` first.
- **Search** — `pg_trgm` word similarity and substring, without lemmatization (roadmap §3).
- **The assumption "the vote ID grows with time"** was checked once and is not checked automatically.
- **The `question` speech type** (a question to the reporter) is not implemented.
- **`delta_seconds_p90 = 0`** in the `align` statistics looks suspicious (the prototype had 13 s). Worth checking whether the time difference is computed correctly.
- **`unaligned_utterances.csv`** (593), **`unknown_vote_kinds.csv`** (1,075) and **`faction_code_mismatches.csv`** (520) have not been reviewed by hand yet.
- ~~**CI has never run.**~~ **Closed 2026-11-27:** the first push to GitHub; CI passed on its first run in 1 min 26 s (tests 54 s, Testcontainers on `ubuntu-latest`). The test count in CI was not checked: the trx artifact needs a GitHub login.
- ~~**An unverified AppHost sketch in the README**~~ (Ollama, `AddPythonApp` for `eval`, the bot). **Closed 2026-11-28:** deleted when the README was shortened to the idea and the main points; the real AppHost is `src/Rada.AppHost/AppHost.cs`.

## 7. Next steps

### Right away

1. Build the solution and run the tests (548 green expected: 290 core + 89 pipeline + 32 analysis + 22 API + 39 site + 70 MCP + 6 AppHost).
2. Make sure the database container is running; `aspire run` → the site at `http://localhost:5290`, the MCP server at `http://localhost:5300/mcp` (`claude mcp add --transport http rada-local http://localhost:5300/mcp`).
3. **The plugin** — [docs/en/plans/plugin.md](plans/plugin.md): the local part is done (2026-11-30, session 8). Next: shorter rubrics for the cases' LLM graders (one claim per grader; [reports/plugin-evals.md](reports/plugin-evals.md) §3), and `check_answer` for a deputy's summary by year; after the deployment, the public URL as the plugin's default (0.2.0) and claude.ai with the plugin; the connector directory is the owner's decision (plan §7, step 6).
4. **MCP** — [docs/en/plans/mcp.md](plans/mcp.md): the local part is done (2026-11-28, session 6; §16 of the plan says what changed on the way). Next, at the user's word: step 3 (`publish`, the serving snapshot in a `serving` schema), step 4 (the AppHost's publish model, `aspire publish` → Bicep, nothing created), step 5 ☁️ (Azure Poland Central: Container Apps 0–1 replicas, PostgreSQL Flexible B1ms; about $19–24 a month, $0–3 with the free account or Azure for Students; the user logs in to `az` himself), then claude.ai as a custom connector and the scenarios there.
5. **The MVP** — [docs/en/plans/mvp.md](plans/mvp.md) (decided 2026-11-27): a proof of concept for an interview on bill 5599, steps S1–S7 (S8 if a day is left). **S1, S2 and S4–S7 are done (2026-11-27, session 4).** **S3 is done (2026-11-29, session 7)** on the dev set: 14 of 54 gross errors, the M3 gate is not passed (M3 design §1). Next: **S3b**, an honest number on a held-out sample (plan §4; which family to take is the owner's decision), then v3 and the code changes from the M3 design §1. Separately, **S8** (a demo without the full data and the GPU, plan §4). New commits go straight to `main`; push it at the end of the session once the tests are green (§1).
6. M3, for reference: **the implementation plan** — [docs/en/plans/m3-implementation.md](plans/m3-implementation.md) (stages A–H, gates, practice); the design — [docs/en/plans/m3-speech-analysis.md](plans/m3-speech-analysis.md). Local only. **A, B, C done on 2026-10-31; D, E, F on 2026-11-01.** **G also on 2026-11-01.** **The stage H code on 2026-11-16** (`analysis-report`, `export-review`, the «Аналіз промов» ("Speech analysis") section in `report`). The same day: the measurement of draft8 against v1 on a fresh sample (94 speeches, `data/spikes/m3-2026-11-16/`) and **prompt v2 = draft8** (M3 design §1, §5). The M3 set with v2 was started overnight from a published Release build (`dotnet publish src/Rada.Pipeline -c Release -o <folder outside the repository>`, so that tests could rebuild `bin/`), log in `data/logs/analyze-m3-2026-11-16.log`. **Finished on 2026-11-17**, the automatic gates passed; `materialize`, `analysis-report`, `export-review --bills 5599`, `report` and the roadmap are done. **Next:** the user's manual review of `eval/review/5599-speech-analysis-v2-qwen3-8b-t0.7.csv` (the last M3 gate); then M4. A known defect for the next prompt version: claims cut off at a `"` quotation mark (M3 design §1). Before runs, check that `qwen3:8b` is entirely in VRAM (`/api/ps`; `analyze` warns by itself after the first answer).
7. The gold-set labelling (G1, G4, G2b) waits until after the MVP (M4).

The visual check of the site was done on 2026-10-25 (§3).

### M3 — speech analysis (algorithms §7–§8, roadmap)

> The detailed plan and the qwen3:8b measurement are in [docs/en/plans/m3-speech-analysis.md](plans/m3-speech-analysis.md); below are the initial guidelines from M2.

**What to build:**
- `Rada.Analysis` — the only place with an LLM:
  - prompt v1 as a file in `src/Rada.Analysis/Prompts/` with a semantic version and a hash;
  - structured output from C# types through `IChatClient` (Microsoft.Extensions.AI);
  - k runs, the final label by majority, `agreement`;
  - one repair attempt for invalid output;
  - a cache keyed by (`text_hash`, prompt version, model, run number).
- The speaker's name and faction are hidden from the model; self-introductions are masked.
- **Quote verification** (§7.8): normalisation with a position map, `exact` / `snapped` (Smith–Waterman ≥ 0.90) / `rejected`. The v1 tests (`test_evidence_verification_tool.py` from the `v1-prototype` tag) carry over as a specification.
- **New tables** — a new migration 0009: `analysis_runs`, `stances`, `arguments`.
- **Pages:** the fields `stance` and `arguments` are added to the `Rada.Core/Pages` contract. The site shows them marked `speech_llm`, with the model, the prompt version and the share of agreeing runs.
- **Scope of the first run:** 5599 and 20 bills on different topics, all substantive speeches (without `procedural`).

**What the machine has:**
- Ollama 0.20.0: `qwen3:8b` (5.2 GB), `gemma4:e4b` (9.6 GB), `bge-m3`;
- an RTX 4050 GPU with 6 GB: `qwen3:8b` barely fits, `gemma4:e4b` does not — part of it runs on the CPU, so it is slow.

**Measured on 2026-10-25** (`research/spikes/m3_local_llm.py`, 92 speeches, plan §1):
- volume: 20,110 substantive speeches in 1,612 families, 3.52 million words; median 134 words, p90 — 288; 60 speeches over 1,500 words (amendment marathons — v1 skips them);
- qwen3:8b: valid output 92 / 92 (2 after repair), quotes exact 89.1 %, snapped 7.0 %, rejected 3.9 %; 20 s per speech (p50), ≈ 1,720 input tokens and 526 output tokens;
- the stance agrees with the speaker's own vote in 74 % for bills, but in debates on cancellation only in 11 % (89 % if it is read as the attitude to the law) → in `CANCEL`, ask about the law;
- the model never once said `unclear`, reads sarcasm literally, and makes up a `claim`;
- T = 0: labels are stable, texts are not; T = 0.7: unanimous in 9 of 15, and it is the doubtful speeches that "jump".
- the M3 set (5599 + 20 families) — 421 speeches; cost estimate for k = 3: Haiku 5.5 ≈ $0.6, Sonnet 5.5 ≈ $11; a full pass at k = 3: ≈ $26 / ≈ $510 (Batches −50 %).

**Quick test of the second draft** (2026-10-31, 30 speeches on 5599, `research/spikes/m3_quick_test/`; the comparison with Claude's reading is a reference point, not a gold set): the first draft — 20 / 26 label matches, the second — 17 / 26. The second fixed the style of `claim` (0 / 80 «Промовець…», "The speaker…") and the quotes (truncation, duplicates), but renaming `target` to `subject` gave 21 / 30 `other_bill`, and explaining cancellation through a double negative flipped two «за» ("for") stances. The model does not recognise procedural speeches (1 of 6) and never says `unclear`. Conclusion: change the prompt one edit at a time, with a measurement. The run results (`*.jsonl`) and the sample are in the scratchpad of the 2026-10-24 session (`…/ecddf1bd-…/scratchpad/m3/`), but they can be reproduced from `research/spikes/m3_sample.sql` and the script.

**Prompt v1, one edit at a time** (2026-10-31, M3 design §1): v1 = the first draft + an impersonal `claim` + procedural speeches + irony (`--prompt draft6`); «Предмет позиції: закон № N» ("The subject of the stance: law No. N") for cancellation changed nothing and was not accepted. On 30 speeches: pro ↔ con errors 2 → 0, `procedure` with 3 runs 7 → 15 of 27, «Промовець…» ("The speaker…") in `claim` 17 → 0. On 92: valid output 92 / 92, but **6.0 % rejected quotes** (the first draft — 3.9 %) — the ≤ 5 % gate is not passed. **The cause is the `claim` edit** (2026-11-01, the same 92 at T = 0: draft1 3.1 %, `claim` alone 5.2 %, v1 6.0 %; `not_found` 2 → 9): the model drops words inside a quote, fitting it to the claim (M3 design §1). An edit about quotes (draft7) was measured on 65 speeches and **not accepted**: `not_found` 5 → 6, pro ↔ con errors 0 → 3. The prompt stays v1; the next variants (remove «лише те, що сказано в абзаці з цитатою», "only what is said in the paragraph with the quote"; or relax the threshold for short quotes, with the user's consent) — M3 design §1.

**The user's decisions (2026-10-31):** local models only, $0; k = 3 at T = 0.7 for the M3 set (overnight); the model's conclusions on the site until M4 — behind the `Site:ShowModelConclusions` flag, off by default; `aspire.config.json` — committed.

**Done when:** `rejected` ≤ 5 %, invalid output ≤ 1 %, a manual review of 5599 without gross errors, a new report in `eval/reports/`. Per AGENTS.md, every prompt change ships with a new report.

### Further along the roadmap

- **M4** — `eval/` in Python: metrics, baselines, E1–E5.
- **M5** — discrepancies and the argument map.
- **M6** — open questions and the bot.
- **M7** — publication (static export or a server), scheduled data updates, Rada transcripts after 2023-11.
