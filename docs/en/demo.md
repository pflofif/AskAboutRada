**English** · [Українська](../uk/demo.md)

# The demo: bill 5599 in six minutes

> For the author, at a job interview: what to open, what to say, which decisions to name and which limits to say out loud. The plan is [plans/mvp.md](plans/mvp.md) §5; the numbers are those of 2026-11-27. The site's labels are quoted in Ukrainian, as the site shows them.

## 1. Before the interview

- Start the demo: `aspire run --launch-profile demo` (the site shows the model's conclusions). Wait until `web` is healthy and open `http://localhost:5290` once: the first request takes about 3 s while the code warms up.
- No model runs and no network during the demo: the site reads precomputed pages from the local database. Ollama may stay off.
- Tabs, in order: the home page; `/bills/5599`; its first reading, `/bills/5599/debates/2021-07-01/20210701183`; the report of Malyuska that opens it (the first speech of that debate, «Повний текст»); `/deputies/238`; `/about`; the repository on GitHub (README, `eval/reports/`, `docs/en/reports/`).
- If the laptop fails: the screenshots in [images/](../images/) show the same pages, desktop and phone.

## 2. The walkthrough (about 6 minutes)

About three and a half minutes of speech; the rest is clicking, expanding and scrolling.

### 2.1 The problem (30 s): the home page

**Show:** the title, then «Добірка обговорень» with № 5599 first.

**Say:** "Ukraine's parliament publishes two things separately: verbatim transcripts of what deputies say, and the roll-call results of how they vote. Nobody joins them. AskAboutRada joins them bill by bill: who argued what at each stage, in their own words, and how each faction voted at that moment. This list holds the bills where a local language model also read the speeches. I'll take 5599, the law on oligarchs."

### 2.2 The bill (60 s): `/bills/5599`

**Show:** the table «Розгляд у залі»: the first reading on 01.07.2021, «за основу» 275 / 39; the second reading on 23.09.2021, «в цілому» 279 / 54 after 17 votes; on 19.10.2021 twelve resolutions to cancel the decision, from 67 to 86 votes for, none adopted. Then «Сім'я законопроєкту: 20 номерів»: the alternative bills 5599-1 … 5599-3 and the resolutions.

**Say:** "This page comes from the Rada's open data alone: the bill register, the agenda chronology and 9.37 million roll-call records. Showing it is easy; stitching it is the work. A transcript does not say which bill a speech is about, so the pipeline aligns every utterance with the agenda chronology and finds the moment of each vote in the text."

### 2.3 The first reading (60 s): the debate page

**Show:** the votes of the day; under «за основу» the breakdown «За фракціями на момент голосування» is already open: «Слуга народу» 231 for, «Європейська солідарність» 24 against, «Голос» 13 against, «Батьківщина» 16 abstained, «Опозиційна платформа-за життя» 44 absent. Below, 8 speeches: the report, the co-report, the debate, an explanation of vote.

**Say:** "The faction here is the one the deputy belonged to at that minute. The portal's own faction codes in the roll-call records were regenerated later and are wrong for 13 % of the records before November 2023, so membership comes from the deputies' transition statements instead. Every speech links to the official stenogram."

### 2.4 A speech the model read (90 s): Malyuska's report

**Show:** the box «висновок моделі»: «за», 3/3, a short rationale, three arguments. Hover over the badge: «qwen3:8b · промпт 2.0.0 · якість ще не виміряно». Scroll to the highlighted quotes in the text.

**Say:** "This box is the only place where a language model is involved. It's qwen3:8b, running locally on my laptop's 6 GB GPU, so it costs nothing, and it never sees who is speaking: the name and the faction are masked. It returns a stance and up to three arguments, each with a quote. Then code takes over: every quote must be in the paragraph the model pointed to, verbatim or with a word alignment of at least 0.90, or it is dropped. Over the 21 bills, 4.3 % of quotes were rejected and never shown. Each speech is read three times at temperature 0.7: 3/3 means all runs agreed, and below 60 % agreement the stance becomes 'unclear'."

### 2.5 A deputy (45 s): `/deputies/238`, the co-reporter

**Show:** «Фракція в часі», the votes by year, «Не так, як більшість фракції»: 5.0 % (1,019 of 20,245).

**Say:** "The same data from the deputy's side: factions over time, and how often they voted otherwise than the majority of their faction. That is a rule over votes only, 'for' against 'not for' among those present, in factions with at least five present; no model."

### 2.6 Honesty and architecture (60 s): «Про дані» and the repository

**Show:** «Про дані» → «Обмеження»; in the repository, `docs/en/reports/data-quality.md`, the evaluation report in `eval/reports/` and `docs/en/reports/web-performance.md`.

**Say:** "Every number has a report in the repository, including what failed. The architecture: a .NET 11 pipeline of idempotent stages, run by Aspire next to PostgreSQL; everything is precomputed into JSON pages, and a read-only API and a server-rendered Blazor site serve them, every bill page in under 80 ms. 416 tests, the integration ones on a real PostgreSQL in Docker. What I have not measured yet is how often the model's stance is right; that is the next milestone."

## 3. Engineering decisions worth naming

- **The model only reads; facts come from data.** Votes, factions, dates, stages and reporters never come from a model.
- **Quotes are checked by code.** Normalisation with a map back to the original positions; a quote is `exact`, `snapped` (Smith–Waterman word alignment, similarity ≥ 0.90) or `rejected`, and the pages show the first two in the transcript's own words.
- **Neutral by design.** The speaker's name and faction are hidden from the model; no rule or prompt is specific to a faction or a person.
- **The faction at the moment of a vote** comes from the transition statements, bounded by the mandate, not from the portal's codes.
- **Precomputed and read-only.** `materialize` writes every page as JSON; the API serves it as it is with an ETag; the site is static SSR without scripts.
- **Idempotent stages.** Upserts by the sources' natural keys; migrations are append-only, each checked against its SQL as released; source errors go to review CSVs instead of being hidden.
- **Prompt changes are measured one edit at a time.** Removing one instruction (prompt v1 → v2) cut rejected quotes from 5.0 % to 2.1 % on 94 speeches with the same labels; an edit aimed at quotes made things worse and was not accepted.
- **Local model, $0, by decision.** The client sits behind `IChatClient`, so a cloud provider is a configuration change; reading the 21 bills with a small cloud model was estimated at about $0.60.
- **Types that make wrong states impossible.** A quote check and a model call are C# 15 closed hierarchies, so every case must be handled.

## 4. Limits to say out loud

- The accuracy of the model's reading is not measured yet: a person is reviewing the 54 speeches on 5599, and there is no gold set before M4.
- An 8B local model reads sarcasm literally, does not always recognise procedural speeches, and sometimes cuts a claim at a quotation mark (the next prompt version).
- Transcripts end in November 2023 (ParlaMint-UA 4.0.1); later bills have votes only.
- Only 21 bills are read: a full pass is about 5 days of this GPU.
- Nothing is deployed publicly; the demo runs on the author's laptop.

## 5. Likely questions

**Why a local 8B model and not a large cloud one?** A pet project with a $0 budget, and the result is reproducible on one laptop. The model sits behind an interface; a cloud model would cost under a dollar for these 21 bills, and the gold sets of M4 are what would justify a switch.

**How do you know the stance is right?** Not yet, and the site says so. What is known: the output is always valid, the quotes are real, and the runs agree or the stance becomes 'unclear'. The person's review of 5599 gives the first number; M4 adds gold sets and baselines.

**What stops the model from inventing a quote?** Code: a quote that is not in the paragraph is rejected and never shown (4.3 %). The evaluation report lists the reasons and examples.

**How does a speech get linked to a bill?** Utterances of the transcript are aligned with the events of the agenda chronology by time and order, and votes are anchored to the paragraph where the chair announces the result. What does not align goes to a review CSV (593 utterances).

**Why precompute instead of answering questions with an LLM at request time?** The data changes once per sitting day. Precomputed pages are fast, cacheable and reviewable, and no model sits on the request path. Open questions over the data are a later milestone (M6).

**How long does a rebuild take?** About seven minutes for the data stages on the full data once the sources are downloaded ([running](running.md)); the model's reading is separate, about an hour for 5599 at three runs.

**What was the hardest data problem?** The faction codes in the roll-call records. Deputies of «Опозиційна платформа-за життя» voted in 2021 inside groups created in 2022: the portal regenerated the chronology in 2024–2026 with the membership of that moment, so the code is wrong for 13.3 % of the records before 2023-11. The one file it did not regenerate (2021-12-23) agrees with the transition statements on 846 records of 846, so the faction comes from those statements.

**What comes next?** Measure (M4: gold sets, baselines), then the full pass and the "said ↔ voted" discrepancies (M5), then open questions (M6).

**Did you use AI to build it?** Yes, Claude Code as a development assistant: code, prompt debugging, documents, under my decisions and review. In the product, only the local model reads speeches, and people label the gold sets.

## 6. If something goes wrong

| Symptom | Fix |
|---|---|
| The site does not open | `docker ps`: the database container must run (`docker start postgres-1098126b`), then `aspire run --launch-profile demo` again |
| No «висновок моделі» boxes | The site was started without the demo profile: restart with `--launch-profile demo` |
| The first page is slow | The code warms up once, about 3 s |
| No network | Nothing in the demo needs it |
