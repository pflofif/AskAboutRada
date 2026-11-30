**English** · [Українська](../uk/roadmap.md)

# Roadmap

> The milestones, the risks and the decisions still open. The state of the work, session by session, is in [progress.md](progress.md).

## 1. Milestones

> **The current goal (2026-11-27) is the MVP:** a proof of concept to show at an interview, on bill 5599 — [docs/en/plans/mvp.md](plans/mvp.md). M0–M3 below are done apart from the manual review of 5599, which is step S3 of the MVP; M4–M7 come after the MVP.

The targets are starting values; the first evaluation report calibrates them.

### M0. Foundation ✅
- [x] The v1 prototype kept as commit `a3ecffd` (tag `v1-prototype`); its Python application removed
- [x] .NET solution: `Rada.AppHost`, `Rada.ServiceDefaults`, `Rada.Core`, `Rada.Data`, `Rada.Pipeline` + test projects
- [x] Database schema (migration `0001_initial`) and a migrator that verifies checksums; CI (build + tests)
- [x] `fetch` + `data/manifest.json` with conditional requests (ETag / Last-Modified)

**Done when:** `aspire run` brings up PostgreSQL, `fetch` creates the manifest, CI is green.
Checked locally: PostgreSQL 18.6 + pgvector from the AppHost, `migrate` creates 21 tables, 27 tests pass. CI has been green since its first run on GitHub (2026-11-27).

### M1. Data without an LLM (code ready; manual labelling left)
- [x] Fixtures: both sittings of 2021-07-01 and 2021-09-23 and those days of the chronology (5599, first and second reading)
- [x] `ingest-parlamint`, `ingest-rada`: incremental by file SHA-256, `--force` rereads everything
- [x] `link-persons`, `align` (with the monotonicity constraint), vote anchors
- [x] Bill families, stages, vote semantics, speeches and speech types (`debates`)
- [x] Data-quality report ([`docs/en/reports/data-quality.md`](reports/data-quality.md)), gold set templates (`sample-gold`)
- [ ] Manual labelling of the gold sets G1, G4, G2b ([`eval/gold/`](../../eval/gold/))
- [x] **Milestone:** the facts about 5599 (`bill 5599`) match the manual trace ([design](design.md) §2): 8 speakers at the first reading, 4 votes on 01.07.2021, 13 amendments and «в цілому» ("as a whole") on 23.09.2021, 12 resolutions cancelling the decision on 19.10.2021

**Done when:**
- 0 linking conflicts — **done:** 453 persons → 459 roll-call ids;
- `other` < 1 % of votes in the period with transcripts — **done:** 0.6 %;
- ≥ 97 % of the «За-NNN» tallies are tied to votes — **done:** 97.3 %;
- G1 ≥ 98 % for deputies' utterances, G4 ≥ 97 %, G2b macro-F1 ≥ 0.85 — **waiting for labelling**.

The share of direct matches for deputies' utterances is 98.3 %, below the prototype's 98.7 %. That is the price of monotonicity: the prototype counted matches that cross each other in time, and such utterances now take their question from their neighbours (`fill`). So the criterion is accuracy on G1, not the share of `direct`.

### M2. Web demo of facts ✅
- [x] The faction at the moment of a vote or speech comes from the transition statements (`mps-trans_fr.csv`), not from the codes in the roll-call results, which are wrong for 13.3 % of votes before 2023-11 ([data](data.md) §3)
- [x] `materialize`: faction breakdown of votes, 3,308 bill pages and 465 deputy pages — 15–20 s
- [x] `Rada.Api` (read-only): pages, search by number and title, a deputy's votes, the full text of a speech, `meta`
- [x] `Rada.Web` (Blazor, static SSR only): bill, a separate debate of a large family, deputy, the deputy's votes, speech, search, «Про дані» ("About the data")
- [x] Links to the official transcripts and bill cards, faction breakdown of votes, provenance on every page
- [x] The `api` and `web` resources in the AppHost; measurement with `tools/bench-pages.cs`

**Done when:** the pages of all bills debated in the overlap period open in under 300 ms. There are 2,710 such agenda questions with speeches, in 1,618 families.

**Done:**
- of the 1,618 pages, none is slower than the target: p50 is 2 ms, p99 is 14 ms, the slowest (2178) takes 68 ms;
- other pages of the site take no longer than 134 ms (search for «бюджет», "budget");
- the first request to a freshly started site takes about 3 s (JIT) and does not count against the target;
- details are in [`docs/en/reports/web-performance.md`](reports/web-performance.md).

**Caveats:**
- families with more than 150 votes or speeches (16 of 3,308) show each debate as a separate page: on a single page, 2178 would be 9 MB of HTML;
- a static export for a public demo is deferred to M7 (§3): the site has no state and no JS, so an export is a crawl of all URLs.

**Visual check** (`tools/screenshots.cs`, 1280 and 390 px, light and dark theme, 9 pages): fixed empty CSS when started from `bin/` outside Development, 404 pages without the header, tables overflowing on a phone (up to 798 px on a 390 px screen), words run together and numbers broken across lines. Now none of the checked pages is wider than the screen.

### M3. Speech analysis
Design: [docs/en/plans/m3-speech-analysis.md](plans/m3-speech-analysis.md) — structure, prompt, schema, masking, cache, migration, commands, quote verification, tests and measurements of the local model. Order of work: [docs/en/plans/m3-implementation.md](plans/m3-implementation.md). Decision of 2026-10-31: local models only.

- [x] `Rada.Analysis`: prompt v2 (v1 + an edit that halved the rejected quotes; M3 design §1), structured output, k runs, cache
- [x] Quote verification ([algorithms](algorithms.md) §8) with the v1 tests as the specification
- [x] A run on 5599 and 20 bills on different topics (2026-11-17: 401 speeches × 3 runs, `qwen3:8b`, T = 0.7; 0 % invalid, 4.3 % of quotes rejected; report: [eval/reports/](../../eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md))
- [ ] Manual review of 5599 by the user — [eval/review/](manual-review.md)

**Done when:** `rejected` ≤ 5 %, invalid structured output ≤ 1 %, the manual review of 5599 finds no gross errors.

### MCP for Claude
Plan: [docs/en/plans/mcp.md](plans/mcp.md) (2026-11-28); the server: [mcp.md](mcp.md). Claude asks the facts itself, through a remote MCP server: the server calls no model, and the model's conclusions are offered only when switched on.

- [x] `src/Rada.Mcp`: eleven tools over the stored pages, stateless Streamable HTTP, guards for a public endpoint; tested end to end, on the full database and with Claude Code (2026-11-28)
- [x] The plugin `askaboutrada` ([plugin.md](plugin.md), plan [plans/plugin.md](plans/plugin.md)): the server with the skill `ask` (routing, the answer's format, the rules), the server's `check_answer` for every quote and vote number, this repository as its marketplace, 17 eval cases for `claude plugin eval` (2026-11-30)
- [ ] The serving snapshot (`publish`) and the deployment to Azure Container Apps with PostgreSQL Flexible Server (decisions D1–D7 of the plan accepted on 2026-11-28; the deployment comes later, at the user's word)
- [ ] claude.ai as a custom connector; the scenarios of the plan in claude.ai

**Done when:** claude.ai answers the questions of the plan from the public URL, and one command brings the cloud up and one tears it down.

### M4. Measurement
- [ ] `eval/` (Python): metrics, baselines, E1–E5
- [ ] G2: ≥ 300 speeches, a second annotator on 30 %, κ
- [ ] **Milestone:** the first report in `eval/reports/` with stance accuracy, equal error rates across factions, stability and cost; a decision on the model for the full pass

### M5. Discrepancies and the full pass
- [ ] A full `analyze` of all bills in the overlap period
- [ ] Discrepancies ([algorithms](algorithms.md) §9) with a manual check; argument map and summaries (algorithms §10)

**Done when:** discrepancy precision ≥ 90 % on a checked sample.

### M6. Open questions and the bot
- [ ] Paragraph embeddings, hybrid search
- [ ] The agent ([algorithms](algorithms.md) §11), G5
- [ ] `Rada.Bot`

**Done when:** citation precision ≥ 95 % on G5.

### M7. Publication and beyond
- [ ] A public demo: a static export of the pages or a deployment through Aspire
- [ ] Scheduled updates of the Rada data; votes after 2023-11 without speeches
- [ ] Rada transcripts (`stenogram_mon-skl9`) as a second source of speeches after 2023-11
- [ ] An English interface based on ParlaMint's machine translation

---

## 2. Risks

| Risk | Consequence | How we address it |
|---|---|---|
| The Rada portal changes its format or becomes unavailable | the build breaks | snapshots with a manifest and SHA-256; parsers covered by tests on fixtures; build from the last snapshot |
| Only 2019–2023 available locally | incomplete coverage | coverage is shown in the interface; Rada transcripts at M7 |
| Errors at question boundaries (the chair, «з мотивів», explanations of vote) | a speech lands in someone else's debate | monotonic alignment, the method is stored, G1, the `unaligned_utterances.csv` report |
| Model bias towards factions | unfair conclusions | name and faction hidden, the same prompt, error rates per faction in every report (E2) |
| A false claim about a specific person | harm to a real person | conservative discrepancy rules, `unclear` by default, the quote always visible, a `data-error` correction process |
| LLM cost | limits on experiments | estimate in advance, cache by hash, local models, configurable k |
| Ambiguous bill families (`2178-10`) | wrong grouping | role from `bills_main`, manual corrections in `data/overrides/` |
| Ollama in Docker on Windows without GPU access | slow embeddings and local models | connect to Ollama on the host through a connection string |

---

## 3. Open decisions

These decisions are written up as ADRs in `docs/adr/` when they become necessary.

1. **A cloud LLM provider for the main pass.** Decided on 2026-10-31: not needed, local models only (a pet project, no spending). E1 compares local models with each other.
2. **Public demo: static export or a server.** A static site is free and fast, but has no open questions. A server has them, but with costs and limits. Decided at M2: neither for now, the decision moves to M7. The site is already stateless, with no JS and no forms apart from the GET search, so a static export will be a crawl of all URLs.
3. **A second source of transcripts after 2023-11.** The Rada transcripts need their own parser. Alignment with the chronology works the same way if they have timestamps; this needs checking.
4. **Lemmatisation for full-text search.** Options: `simple` + `pg_trgm` (to start), lemmas from the linguistically annotated version of ParlaMint-UA (`.ana`), or a lemmatiser of our own.
