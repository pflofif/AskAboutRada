**English** · [Українська](../../uk/plans/m3-implementation.md)

# M3 — execution plan

> For the agent that continues the work in a new session, and for the user. Written 2026-10-31.
> **What** we build and **why** is in [m3-speech-analysis.md](m3-speech-analysis.md) (design, measurements, lessons). The state of the environment, data quirks and pitfalls are in [../progress.md](../progress.md). This document holds **the order of work, the definitions of done and the working practice**. If this document and the design disagree, this one is right; fix the discrepancy in both.

## 1. Where we are

> 2026-11-27: stage H's run and report are done (2026-11-17); the last gate, the user's manual review of 5599, is now step S3 of the [MVP plan](mvp.md), which is the active plan.
>
> Updated 2026-11-01, session 2: stages **D, E, F, G are done**. Stage **H** is left (the M3 set overnight, the report); before it, the prompt edit about quotes (stage A, caveat; draft7 is being measured).
>
> 2026-10-31, session 1: stages **A, B, C**.

- **M2 is done** and checked in a browser (`tools/screenshots.cs`).
- **Prompt v1 is assembled** (stage A): draft 1 + the `claim` style + procedural speeches + irony — `research/spikes/m3_local_llm.py --prompt draft6`; the text is in design §5, the numbers for each edit in design §1. The edit «Предмет позиції: закон № N» ("Subject of the stance: law No. N") for cancellations was measured and **not accepted**. On 92 speeches: valid output 92 / 92, **rejected quotes 6.0 %, above the 5 % gate** (the first draft: 3.9 %); open until stage H.
- **Linking speeches to amendments is fixed** (stage B) and recomputed on the full data: 991 speeches were linked to an amendment that had already been voted on, now 0; doubtful ones (the speech names only other amendments' numbers) are in `data/review/amendment_mentions.csv`, 146.
- **The pure analysis logic exists** (stage C): `Rada.Core/Analysis` — `QuoteNormalizer`, `QuoteVerifier`, `SpeakerMask`, `StanceTally`, `AnalysisInput`, `SpeechAnalysisOutput` / `OutputValidator`. Checked against the spike: quote verdicts 76 / 76, input rendering 92 / 92.
- **The analysis tables exist** (stage D): migration 0009 (applied to the full database), `AnalysisStore`.
- **`Rada.Analysis` exists** (stage E): prompt v1 and the schema are embedded byte for byte as the spike's draft6 (a test recomputes the spike's hash), our own `OllamaChatClient`, `SpeechAnalyzer`.
- **The `analyze` and `verify-quotes` commands exist** (stage F); `--dry-run` on the full data: 5599 — 54 calls, the M3 set at k = 3 — 1,203.
- **Pages, the API and the site show the analysis** (stage G); the site only with the `Site:ShowModelConclusions` flag.
- Branch `v3`, 390 tests green (233 core + 71 pipeline + 28 analysis + 21 API + 37 site); nothing pushed.

## 2. Decisions in force

| Decision | Source |
|---|---|
| **Only local models through Ollama, $0.** No cloud SDKs or keys; `IChatClient` stays as the abstraction | user, 2026-10-31 |
| Claude in the session is an assistant (code, prompt debugging, error analysis, reading small samples as a reference point), **not an analyser in the pipeline**; never edit the model's answers by hand, only the prompt or the code, followed by a rerun | user, 2026-10-31 |
| Gold sets (G1, G2, G2b, G4) are labelled by a person | AGENTS.md, user |
| Model `qwen3:8b`, `think: false`, context 4,096 (longer speeches: 8,192) | measurement |
| The prompt is in Ukrainian; arguments are generated before the stance; `target ∈ {bill, procedure, other_bill}` — **do not rename** `bill` | design §5–6, quick test |
| **Prompt v1 = `draft6`** (design §5); the user message as in draft 1 (`AnalysisInput`) | stage A, 2026-10-31 |
| **Prompt v2 = `draft8`** (v1 without «лише те, що сказано в абзаці з цитатою», "only what is said in the paragraph with the quote"): rejected quotes 5.0 % → 2.1 % on 94 speeches, the same labels; the M3 set is computed with v2 | measurement, design §1, 2026-11-16 |
| Resolution cancelling the decision: the stance is towards **the law itself**; the sign relative to the vote comes from polarity −1 in code; the input has **no** separate «Предмет позиції» ("Subject of the stance") line, since it changed nothing (8 / 10 both with and without it) | measurement (89 % / 11 %), stage A |
| Speeches over 1,500 words are skipped in v1 (`skipped: too_long`, 60 of them) | design §4 |
| Analysis tables have **no FK** to `speeches` / `segments`; cache by `input_hash` | design §8–9 |
| **k = 3 at T = 0.7** for the M3 set, an overnight run | user, 2026-10-31 |
| The model's conclusions on the site until M4 sit behind the `Site:ShowModelConclusions` flag, **off by default** | user, 2026-10-31 |
| `aspire.config.json` is committed in a separate commit | user, 2026-10-31 |
| The Ollama client is our own `OllamaChatClient` over `IChatClient` from `Microsoft.Extensions.AI.Abstractions` (already in the build through Aspire), **without** `OllamaSharp` and `Microsoft.Extensions.AI`: nothing to download, and it sends exactly what was measured in the spike. Reversible: another client can stand behind the same `IChatClient` | Claude, 2026-11-01 (design §3) |
| Output still invalid after the repair attempt is final for its cache key (a rerun does not repeat it); `error` is repeated | Claude, 2026-11-01 (design §8) |

## 3. Stages

Each stage is logical commits with tests; at the end of a stage, a short report to the user with numbers. Proposed split into sessions: **session 1 — A, B, C**; session 2 — D, E, F; session 3 — G, H. End a session with `docs/en/progress.md` and this document updated, even if the stage is not finished.

### A. Prompt v1 (spike, $0) — ✅ with a caveat, 2026-10-31

> **Done:** v1 = `draft6` (edits 1, 2, 4 accepted, 3 not); the numbers are in design §1, the text in §5. **Caveat:** on 92 speeches validity is 100 %, but rejected quotes are 6.0 % (the first draft: 3.9 %): the ≤ 5 % gate is not passed; the likely cause is the `claim` edit. Check and fix before stage H (design §1, "What next"). 2026-11-01: the cause is the `claim` edit (the model skips words inside the quote); an edit about the quote (draft7) was measured and **not accepted**: `not_found` did not decrease, the labels got worse; the next options are in design §1. The doubtful edits (2, 3) were checked with three runs at T = 0.7 only on the speeches where the drafts disagreed or that the edit targets (9 and 10 speeches), not on all 30, which is ten times cheaper. The user can review Claude's reading (10 of 30) if they want.

**Goal:** assemble prompt v1 from the first draft, one edit at a time, each one measured.

1. Reproduce the baseline for comparison: sample → `sample.json` (commands in section 5), a run with `--prompt draft1 --ids research/spikes/m3_quick_test/ids30.txt`. The results of the 2026-10-24 session lie in a temporary folder and may disappear; it is easier to rerun (≈ 15 min).
2. Add drafts 3, 4, … to the spike as new `--prompt` options (do not change the existing ones: their hashes are cited in the design). Each next draft = the previous best + **one** edit, in this order:
   1. the `claim` style from draft 2 (impersonal, without «Промовець…» ("The speaker…"), only what is said in the quoted paragraph);
   2. examples of procedural speeches for `target = procedure` (the Rules of Procedure, the order of consideration, removing the chair, «прошу поставити на голосування» ("please put it to a vote")); the most important edit: right now the model recognises 1 procedural speech of 6;
   3. «Предмет позиції: закон № N» ("Subject of the stance: law No. N") for resolutions cancelling a decision;
   4. irony and rhetorical proposals are not demands.
3. For each edit, `compare.py` against the reading. **Acceptance rule:** label agreement (pro / con / other) does not drop, pro ↔ con errors do not increase, and what the edit targets is fixed. A difference of 1–2 speeches is the noise of a single run; if the result is doubtful, 3 runs at T = 0.7.
4. Run the final draft on all 92 speeches of the sample and make sure that validity ≥ 99 % and rejected ≤ 5 % have not got worse.

**Done when:** the text of v1 and its hash are in design §5, the numbers of all edits in design §1, the spike and `docs/en/research-spikes.md` are updated. If the user wishes, they review 10 of the 30 speeches to compare Claude's reading with their own.

> Stage A comes **before** stage B: fixing the linking will change the `speech_id` of speeches about amendments (the `speech_id` contains the amendment number), and 5 ids in `ids30.txt` will stop existing. After B, update them (lines 13–17; lines 14–17 are marked `data_error` in the reading, because they talk about a different amendment from the one they are linked to).

### B. Linking speeches to amendments (`debates`) — ✅ 2026-10-31

> **Done:** commits `8773b30`, `22ff0b7`. There turned out to be three causes, not one: the reporter presents the next amendment before the chair names it; the chair gives the floor with a bare number after the result of the previous vote («За-54 Рішення не прийнято. 1464, Василь Іванович» ("For: 54. The decision is not adopted. 1464, Vasyl Ivanovych")); the chair lists amendments whose authors «не наполягають» ("do not insist"), and those are not voted on. The rule: a number named by the chair is taken only if the vote on that amendment can still happen (after the speech, or not anchored in the text); otherwise, the amendment voted on next, if the speech names it or the chair has just mentioned amendments. The "before / after" numbers are in `docs/en/progress.md` §3. `ids30.txt` did not change (the same `speech_id`s), but the texts of lines 13–17 are different: the reading is updated; export the quick-test sample again.

**Cause:** `AmendmentOf` in [`src/Rada.Core/Debates/DebateBuilder.cs`](../../../src/Rada.Core/Debates/DebateBuilder.cs) takes **the last number the chair named** before the utterance, even if that amendment has already been voted on. The committee's reporter presents the next "decisive" amendment right after the vote on the previous one, before the chair names it, so the speech gets the previous one's number (in 5599, all 11 speeches: he talks about amendment 43, recorded as 38).

1. Reproduce with a test on the fixtures (the day 2021-09-23 is in `tests/fixtures/`): Venislavskyi's speeches are linked to 10, 38, 43, 271, 344, …; expected: to the amendments he talks about.
2. Fix: do not take a number whose vote already happened before the utterance; if the speech itself names the number of the next amendment vote, take that one. No rules for specific people.
3. Recompute `debates` → `materialize` → `report` on the full data. Report in numbers: how many speeches changed their number; how many of the 109 speeches that name only other amendments' numbers now match; whether new discrepancies appeared. Write to `data/review/` if anything stays doubtful.

**Done when:** in 5599 all of the reporter's speeches are linked to the amendments he names; tests are green; `data-quality.md` is regenerated; `docs/en/progress.md` §4 and the technical debt are updated.

### C. Pure analysis logic — `Rada.Core/Analysis` — ✅ 2026-10-31

> **Done:** 71 new tests. Comparison with the spike on the same data: verdicts 76 / 76 quotes, rendering 92 / 92 messages, masking 444 / 455 paragraphs (the rest are deliberate differences: a first name with a surname is one marker, «-ий» in oblique cases is now masked, «групами голоси» ("votes by groups") is not).

No packages and no models. Per design §4, §7, §11:
- `QuoteNormalizer` — normalisation with a position map (apostrophes, quotation marks, dashes, spaces, case, «проєкт» ≡ «проект», Latin look-alikes);
- `QuoteVerifier` — `exact` / `snapped` (Smith–Waterman on words ≥ 0.90, length 0.8–1.25) / `rejected` with a reason; trimming verbatim quotes over 300 characters to a sentence boundary (`trimmed`); `relocated` within the same speech;
- `SpeakerMask` — the speaker's name (all variants from `person_names`, grammatical cases) and faction names → `[ПРОМОВЕЦЬ]` / `[ФРАКЦІЯ]` with a map back to `segments.text`;
- `StanceTally` — the majority of k, a tie → `unclear`, agreement, downgrading `pro` / `con` when agreement < 0.6; the rule "`target ≠ bill` → no stance on the subject";
- `AnalysisInput` — rendering the message to the model (the v1 draft from stage A) and `SpeechAnalysisOutput` (the types from design §6).

**Tests:** tests ported from v1 (`git show v1-prototype:tests/test_evidence_verification_tool.py`) and synthetic distortions from design §11; masking on real self-introductions from the sample; a snapshot of the input rendering. Behaviour must match the spike on the same examples.

**Done when:** tests are green, no warnings.

### D. Migration 0009 and `AnalysisStore` — ✅ 2026-11-01

> **Done:** commit `2d98c6b`. Differences from the sketch are in design §9. The M3 set queue on the full data takes 0.14 s, the whole corpus 2.3 s. 7 integration tests, among them: writing a call again replaces the row; `ok` and `invalid` count as done, `error` does not; re-verification replaces the verdicts of its own configuration only; a rerun of `debates` loses no analyses, and the speeches render the same input.

`0009_analysis.sql` per design §9 (no FK to `speeches` / `segments`, indexes on all referencing columns). Store: the speech queue (the set `--bills` / `--set m3` / `--all`, minus those already done by cache key), writing runs right after each call, filling `stances` and `arguments`. **Integration tests:** writing again duplicates nothing; a rerun of `debates` loses no analyses.

### E. `Rada.Analysis` — ✅ 2026-11-01

> **Done:** commit `3100c25`. The network was not needed: `IChatClient` comes from `Microsoft.Extensions.AI.Abstractions` 10.5.2, which was already in the build; the Ollama client is our own (decision in section 2, design §3). The prompt and schema were exported from the spike by a script; a test recomputes the spike's hash `a87bebad693fc232` from them. `AnalysisJson` now rejects missing and `null` required fields (otherwise a `null` would reach a `NOT NULL` in the database); such output goes to repair. 28 tests: hash and schema against the C# types, one repair attempt with the error text, `invalid` without output, `error` without repair, cancellation is not recorded as `error`, call parameters, the request body to Ollama, the model's share in VRAM.

Packages `Microsoft.Extensions.AI` and `OllamaSharp` (network: tell the user what and why; NuGet audit must pass; versions in `Directory.Packages.props`). A new project and the test project `tests/Rada.Analysis.Tests` in `AskAboutRada.slnx`. Prompt v1 is an embedded resource with a version; `PromptCatalog` computes the hash; `SpeechAnalyzer` makes the call with a schema from the types, one repair attempt, statuses `ok` / `invalid` / `error`; limits on calls and time. **Tests** with a fake `IChatClient` (design §13). The real model is never called in tests.

### F. The `analyze` and `verify-quotes` commands — ✅ 2026-11-01

> **Done:** commits `3cafae5`, `bee4b22`; how they work: design §10. 8 integration tests with a deterministic model stub: a call per speech, every stored quote really is paragraph text; a rerun makes 0 calls; k = 3 gives the majority stance; a limit stops the run, the next start continues; a failure is recorded and repeated by the next start; three failures in a row stop the run; `--dry-run` calls nothing; re-verification gives the same verdicts. CLI argument parsing is not covered by tests: a bug in the `--runs` check was found by hand with `--dry-run`. The first real run on 5599 is below.

Per design §10. **Speech selection:** besides `speech_type` and ≤ 1,500 words, at least 25 words: 1,033 "amendment speeches" are shorter («Івченко.», «Так, прошу підтримати.» ("Yes, please support it.")), because the `amendment` type takes precedence over `procedural`. Before starting, check that the model is entirely in VRAM (`analyze` warns after the first answer). During a run, `analyze` resets the Windows sleep timer before each call (`KeepAwake`, commit `f2fb989`): after sleep the Ollama runner hangs. That the laptop really does not fall asleep has not been checked, only that the Windows call does not fail. **First real run:** 5599 (55 substantive speeches after stage B; ≈ 20 min if the model is entirely in VRAM, otherwise ≈ 40); the numbers should be close to the spike's on the same speeches. A rerun makes 0 calls.

> **Run of 2026-11-01** (`analyze --bills 5599`, prompt v1, T = 0, k = 1; the model 85 % in VRAM: the GPU was held by Riot Client, Overwolf and others, and `analyze` warned about it): 54 speeches (one of the 55 is shorter than 25 words), **54 / 54 valid** (49 on the first attempt, 5 after repair), 0 `invalid`, 0 `error`; p50 28.6 s, p90 48 s, ≈ 30 min; 2,185 input and 596 output tokens per call. Quotes: exact 129, snapped 10, **rejected 2 of 141 (1.4 %)**, 2 `relocated`. Stances: pro 28, con 18, unclear 6 (all `procedure` by the code rule), neutral 2.
> **Comparison with the spike** (draft6 on the sample before stage B): the same speech text in 40 of 54; of those, **the model input matched byte for byte (`input_hash`) in 35** (in 5, deliberate masking differences, stage C); the label matched in 35 / 40, the target in 38 / 40, the answer verbatim in only 4 (GPU non-determinism at T = 0, as in section 1 of the design). Rejected quotes on these 40: spike 2 / 110, C# 0 / 110.
> **Rerun:** 0 calls, 54 runs / 54 stances / 141 arguments unchanged.

### G. Pages, API, site — ✅ 2026-11-01

> **Done:** commits `bb7eea5` (contract, `materialize`, API, migration 0010), `bbf4d59` (site). How it is implemented and how it differs from the sketch: design §12. Tests: mapping the analysis in `PageBuilder` (only verified quotes, evidence → paragraphs, `invalid`); `materialize` shows only the analyses of its own configuration; the API returns a speech's analysis, and every quote is paragraph text at its offsets; without the flag the site shows nothing, with the flag it shows the badge, the label, a `<mark>` with the verbatim quote and an honest footer. The fixtures can now be run with the model stub (`FixturePipeline.RunAsync(…, analyse: true)`), so the API and site tests see real analyses. Screenshots: 1280 / 390, light / dark, nothing wider than the screen.


`SpeechAnalysisPage` in the contract (design §12) is a change for the pipeline, the API and the site together. The site shows it behind the `Site:ShowModelConclusions` flag, with the badge «висновок моделі · якість ще не виміряно» ("model's conclusion · quality not yet measured"), the model and the prompt version. Check with screenshots (`tools/screenshots.cs`, 1280 / 390, light / dark).

### H. The M3 set and the report

A run of the M3 set (421 speeches, k as the user decides) **overnight**, in the background with a log. A «Аналіз промов» ("Speech analysis") section in `report`; the report `eval/reports/<date>-<sha>-<prompt>-<model>-t<T>.md` (design §14); `export-review`, a CSV for the user's manual review of 5599. Update `docs/en/running.md`, `docs/en/roadmap.md` and `docs/en/progress.md`.

> **Code done 2026-11-16** (before the run): the «Аналіз промов» ("Speech analysis") section in `report`, the `analysis-report` command (a configuration's report in `eval/reports/`), the `export-review` command (a CSV in `eval/review/`, instructions in `docs/en/manual-review.md`); checked on real analyses of 5599 at T = 0 (54 speeches, 1.4 % rejected), tests on the fixtures. Left: the run of the M3 set, `analysis-report` and `export-review` for its configuration, the user's review of 5599.
>
> **Prompt v2 and the run, 2026-11-16.** Before the run, prompt v2 = draft8 was accepted (design §1, §5): `speech-analysis.v2`, `PromptCatalog.Current`; v1 stays in the catalogue for its own runs. The M3 set (`analyze --set m3 --runs 3 --temperature 0.7`, 1,203 calls) was started the same evening from a published Release build; the log is `data/logs/analyze-m3-2026-11-16.log`.
>
> **Run finished 2026-11-17** (stopped at 587 / 1,203 and resumed without loss): 0 % invalid, 4.3 % of quotes rejected, so the automatic gates are passed; `materialize` (401 analyses on the pages), the report `eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md`, the review CSV `eval/review/5599-speech-analysis-v2-qwen3-8b-t0.7.csv`, `report`. Numbers and flaws: design §1. **The user's manual review of 5599 is left.**

## 4. M3 gates

- invalid output ≤ 1 %, `rejected` ≤ 5 % on the M3 set;
- manual review of 5599 **by the user**: no gross errors;
- a rerun of `analyze` makes 0 calls; a rerun of `debates` loses no analyses;
- a report in `eval/reports/`; all tests green, no warnings.

## 5. Working practice

**Database** (the port is random, Aspire generates the password):

```bash
N=postgres-1098126b
PW=$(docker exec $N printenv POSTGRES_PASSWORD)
PORT=$(docker port $N 5432 | head -1 | awk -F: '{print $NF}')
export ConnectionStrings__rada="Host=localhost;Port=$PORT;Database=rada;Username=postgres;Password=$PW;Command Timeout=600"
```

**Spike and quick test** (`$S` is the current session's scratchpad folder):

```bash
docker exec -i -e PGPASSWORD="$PW" $N psql -U postgres -d rada -At < research/spikes/m3_sample.sql > "$S/sample.json"
python -I -X utf8 research/spikes/m3_local_llm.py "$S/sample.json" "$S/draft1.jsonl" --prompt draft1 --ids research/spikes/m3_quick_test/ids30.txt
python -I -X utf8 research/spikes/m3_quick_test/compare.py research/spikes/m3_quick_test/ids30.txt research/spikes/m3_quick_test/claude_reading.tsv "$S/draft1.jsonl" "$S/draftN.jsonl" "$S/sample.json"
```

`compare.py` takes any number of run files (a file with several runs per speech counts by majority); pass the baseline first, then the new drafts.

**Ollama and the GPU (RTX 4050, 6 GB):**
- before a run: `curl -s localhost:11434/api/ps`; `qwen3:8b` must have `size_vram == size`. If it is less (a browser or another program took VRAM), the speed halves (≈ 14 instead of ≈ 27 tokens/s);
- after the laptop sleeps, the runner hangs (the GPU is empty, requests get no answer): stop the `ollama.exe runner …` process; the server will start a new one. Do not touch the server or the models;
- only one run on the GPU at a time; long ones in the background with a log (the terminal is limited to 10 minutes); the spike itself keeps the laptop from falling asleep.

**Pitfalls** (in detail: `docs/en/progress.md` §5): in Git Bash, `MSYS_NO_PATHCONV=1` for `/bills/…` paths; a heredoc decodes `\n` and ` `, so make edits with escape sequences through Edit; do not build while `Rada.Api.dll` / `Rada.Web.dll` are running; after editing `app.css`, rebuild the site; do not edit applied migrations.

**Network:** only for what is not available locally, and with an explanation of why (NuGet packages in stage E; Ollama models only with the user's consent: each one is gigabytes).

## 6. Risks

| Risk | What we do |
|---|---|
| The quality ceiling of an 8B model (procedural speeches, sarcasm, speculation in `claim`) | measured prompt edits (stage A); a rule in code for `target`; conclusions on the site behind a flag; accuracy on G2 in M4 |
| Claude's reading is not a gold set | for debugging only; the user checks a sample; G2 is labelled by a person |
| The amendment linking fix (stage B) will affect other speeches too | report all changes with before and after numbers; the 5599 fixtures as a regression test |
| The GPU is busy with other programs / sleep | a VRAM check before starting, resuming from where it stopped. On 2026-10-31 a game client, Overwolf and WebView held ≈ 750 MiB: the model was 76–78 % in VRAM, 11–15 tokens/s instead of 27.5, ≈ 40 s per speech |
| The full corpus locally takes ≈ 5 days at k = 1 | not in M3; a decision for M5 (k = 1 for all and k = 3 only for doubtful ones) |
| The rule "`target ≠ bill` → no stance" is too strict: "cancel the law because the Rules of Procedure were violated" is a stance on the law, but the model may call such a speech `procedure` (#23 of the quick test) | keep the rule for M3; on G2 (M4) measure how many stances it loses and, perhaps, keep an explicit `pro` / `con` call despite `procedure` |
