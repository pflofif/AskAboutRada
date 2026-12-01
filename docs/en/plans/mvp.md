**English** · [Українська](../../uk/plans/mvp.md)

# MVP: a proof of concept to show at an interview

> The active plan from 2026-11-27. The full roadmap ([roadmap.md](../roadmap.md), M4–M7) waits until this is done. State and pitfalls are in [../progress.md](../progress.md), the M3 design in [m3-speech-analysis.md](m3-speech-analysis.md).
>
> **Where we are (2026-11-29):** S1–S7 are done; `main` is on GitHub with a green CI. S3 is closed on the 5599 dev set: 14 of 54 gross errors, the M3 gate is not passed (design M3 §1). Next: S3b (an honest number on a held-out sample) and S8, which has not started.

## 1. Goal

In 5–10 minutes at a job interview, show a working system end to end on one bill: transcript → speeches → votes by faction at the time → the model's reading with quotes that code has verified. One transcript is enough for the story, and the flagship is bill **5599** («про олігархів», "on oligarchs"): the first reading on 2021-07-01, the second reading on 2021-09-23, 12 resolutions cancelling the decision on 2021-10-19, and 54 speeches read by the model.

**Done when:**
- the demo (section 5) runs on the author's laptop from `aspire run` with no manual steps in between;
- the repository is presentable: a README whose first screen explains the project with screenshots, a licence, green CI;
- there is one honest number about the quality of the model's reading, measured by a person on speeches seen neither while tuning the prompt nor while working out the rules (5599 is a dev set, so the number comes from S3b).

## 2. What is already done

The hard part is behind us; the MVP is packaging, not new features.

| What | State |
|---|---|
| Data | The whole overlap period 2019-08-29 … 2023-11-10: 433 sittings, 27,775 speeches, 22,666 votes, 9.37 million roll-call records; the faction at the time of every vote |
| Pages | 3,308 bill pages and 465 deputy pages; every bill page opens in under 80 ms (p99 12 ms, 2026-11-27) |
| Model | 21 bill families, 401 speeches × 3 runs of `qwen3:8b` (local, $0): 0 % invalid output, 4.3 % of quotes rejected; on the pages behind `Site:ShowModelConclusions` |
| Quality | 410 tests; data-quality and evaluation reports in both languages |
| Missing | The manual review of 5599; a README for a first-time reader; screenshots; a demo script; CI has never run (the branch was never pushed) |

## 3. Scope

**Must (the MVP):** S1–S7 below.

**Should (if a day is left):** S8, a demo that anyone can run without the full data or a GPU.

**Not now** (stays in the [roadmap](../roadmap.md) as "after the MVP"):
- M4: the Python `eval/` module, gold sets G1, G2, G4, baselines E1–E5;
- M5: the full pass over all bills (≈ 5 days of GPU at k = 1), discrepancies, the argument map;
- M6: embeddings, open questions, the bot;
- M7: a public deployment, scheduled updates, transcripts after 2023-11, an English interface;
- prompt version 3, `speech-analysis.v3` (claims cut at a `"`; design M3 §1) and the technical debt that the demo does not show (progress §6).

## 4. Steps

Estimates are rough and assume one step at a time.

| # | Step | Done when | Estimate |
|---|---|---|---|
| S1 ✅ | **Demo switch** (done 2026-11-27: `aspire run --launch-profile demo`). The AppHost passes `Site__ShowModelConclusions=true` to `web` when started for a demo (a launch profile or a parameter); the default stays off | `aspire run` with the demo switch shows the stance, arguments and highlighted quotes on `/bills/5599` and on a speech page, with the label «висновок моделі» ("model's conclusion") | 30 min |
| S2 ✅ | **Home page as a showcase** (done 2026-11-27: «Добірка обговорень», `/api/analysed-bills`). Next to the 20 latest bills, a list of the analysed families with 5599 first, with the counts of speeches and votes (closes the first item of the progress §6 debt) | The home page leads to 5599 in one click; tests for the API and the page; screenshots at 1280 / 390 px | 1–2 h |
| S3 ✅ | **Review of 5599 (dev set).** Done 2026-11-29: rows 1–15 were reviewed by a person together with Claude, and the rules were worked out on them (`docs/en/manual-review.md`); rows 16–54 were proposed by eight subagents, and a person decided the disputed points. Stance 43 / 54, gross errors **14 / 54 (26 %)**, the M3 gate is not passed; causes and next steps are in the design M3 §1. 5599 is a dev set (v1 and v2 were tuned and the rules worked out on it), so this number is not for the README as a measure of quality | The number is in the design §1 and in the README marked "dev set"; the CSV is committed with the verdicts; the failure is named | done |
| S3b | **An honest number on a held-out sample.** Pick a family from the M3 set already read by v2 (no GPU needed), without speeches from the quick test or the measurement samples; freeze the rules of `manual-review.md`; a person first sets stance and `target` without seeing the model's conclusion (a CSV without the model's columns), then judges the arguments; the tally is the same as in S3 | The number is in the README as the quality of v2, with its interval and sample size; v3 is measured on the same sample. **Started 2026-12-01:** family 3450 (49 speeches, CANCEL, R1, R2; none in the tuning samples), the blind CSV `eval/review/3450-speech-analysis-v2-qwen3-8b-t0.7-blind.csv` waits for the first pass | manual review 1–2 h, tally 1 h |
| S4 ✅ | **Screenshots** (the `rada-site` skill; done 2026-11-27: 20 PNG of five pages, the first reading of 5599 added; how to retake them is in the skill): the 5599 bill page, a speech with the analysis, a deputy page, the home page; desktop and phone, light and dark | PNG files in `docs/images/`, committed, nothing wider than the screen | 30 min |
| S5 ✅ | **README for a first-time reader**, both languages (done 2026-11-27; `LICENSE`: MIT). The first screen: what and why in three sentences, 2–3 screenshots, the pipeline in four steps with the existing diagram, the headline numbers, how to run; the 1,000-line design stays below it. The status line (now "M2") updated; a licence for the code | A reader understands the project without scrolling past the first screen; `LICENSE` exists; links are not broken | 2 h |
| S6 ✅ | **Demo script** (done 2026-11-27) `docs/en/demo.md` / `docs/uk/demo.md`: the clicks of section 5, what to say at each, the engineering decisions worth naming, the limits, likely questions | The walkthrough fits in 5–7 minutes when read aloud | 1 h |
| S7 ✅ | **CI and push** (done 2026-11-27: CI green on its first run, 1 min 26 s; the badge in the README). Push to GitHub, see `.github/workflows/ci.yml` pass on `ubuntu-latest` (integration tests in Docker); `main` is what the repository shows | A green CI badge in the README; `main` is the MVP | 1 h + waiting |
| S8 | *(should)* **A demo without the full data.** A command that builds the database from `tests/fixtures/` (the two days of 5599) and loads the stored answers of the model for those speeches, exported from the full database, so `verify-quotes` and `materialize` show real conclusions with no GPU | A fresh clone shows 5599 with the analysis in a few minutes; tests | half a day |

**Total:** about 1–1.5 days of work for S1–S7 plus 1–2 hours of manual review for S3.

## 5. The demo (what S6 writes down)

1. The home page → bill 5599: three debates, every vote with the breakdown by faction at the time (not the faction codes of the portal, which are wrong for 13 % of votes before 2023-11).
2. The first reading: the reporters and the speakers, each with a link to the official transcript; the vote «за основу» ("as a basis") 275 / 39.
3. A speech with the model's conclusion: stance, up to three arguments, each with a quote that code found verbatim in the speech, highlighted in the full text; the label says the quality is not yet measured.
4. A deputy page: factions over time, votes "against the faction majority".
5. «Про дані» ("About the data") and the reports: what was measured, what failed, what is not done.
6. The architecture in one picture: the pipeline (.NET 11, Aspire, PostgreSQL), the LLM only reads speeches, facts come from data, every quote is verified, everything is precomputed and served read-only.

## 6. Decisions (taken 2026-11-27)

| Decision | Recommendation |
|---|---|
| Where to show the demo | On the author's laptop with the full database (S1–S7); S8 only if there is time |
| Push to GitHub and make the repository public | Yes, after a green CI: it is the portfolio |
| Licence for the code | MIT; the data keep their licences (ParlaMint CC BY 4.0, Rada open data) with attribution as now |
| The manual review | All 54 speeches of 5599; if there is no time, the 10 examples in the M3 report, and say so |
| Model's conclusions on the site | On only in the demo switch; off by default until a gold set measures them |

## 7. Limits to say out loud

- The quality of the model's reading is checked only on the 5599 dev set (54 speeches, verdicts proposed by Claude and confirmed by one person): 26 % gross errors, most of them in the cancellation debates. There is no number on a held-out sample yet (S3b), and no gold set (M4).
- An 8B local model: it reads sarcasm literally and does not always recognise procedural speeches (design M3 §1).
- Transcripts end in 2023-11 (ParlaMint-UA 4.0.1); after that the site has votes only.
- The full pass over all bills has not been run: on this laptop it is about 5 days of GPU.
