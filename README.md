**English** · [Українська](docs/uk/README.md)

# 🏛️ AskAboutRada

[![CI](https://github.com/pflofif/AskAboutRada/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/pflofif/AskAboutRada/actions/workflows/ci.yml)

**What deputies said from the rostrum and how they voted: verbatim quotes from transcripts, official roll-call votes and a published accuracy evaluation.**

AskAboutRada joins the transcripts of the Verkhovna Rada of Ukraine to the Rada's official roll-call votes. A bill page shows who spoke at each stage, word for word, and how every faction voted at that moment. A local language model reads the speeches for the speaker's stance and arguments; code finds each of its quotes in the transcript and drops the ones it cannot find, and no fact (a vote, a faction, a date) ever comes from the model.

> **Status, 2026-11-27:** the MVP of v3. Milestones M0–M2 are done; M3, speech analysis, is done on 21 bills, and its last gate is a person's review of bill 5599. Next is M4, measurement ([roadmap](#14-roadmap)).

<table>
  <tr>
    <td width="75%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/speech-desktop-dark.png">
        <img src="docs/images/speech-desktop-light.png" alt="A speech on bill 5599 with the model's conclusion: the stance, three arguments and the quotes highlighted in the full text">
      </picture>
    </td>
    <td width="25%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/bill-5599-phone-dark.png">
        <img src="docs/images/bill-5599-phone-light.png" alt="Bill 5599 on a phone: its stages in the chamber with the deciding votes">
      </picture>
    </td>
  </tr>
  <tr>
    <td>The report that opened the first reading of bill 5599, with the model's conclusion: the stance, agreed by 3 runs of 3, and three arguments. Each quote is highlighted where code found it in the transcript.</td>
    <td>Bill 5599 on a phone: every stage in the chamber with its deciding vote.</td>
  </tr>
</table>

More screenshots, desktop and phone, light and dark: [docs/images/](docs/images/).

### How it works

1. **Ingest.** The ParlaMint-UA 4.0.1 corpus (TEI XML transcripts, 2019-08 … 2023-11) and the Rada's open data: deputies, faction transitions, the agenda chronology, roll-call votes, bills.
2. **Stitch.** Speakers are linked to deputies, the transcript is aligned with the chronology, and speeches are grouped into the debates of a bill at its stage. Every vote gets each deputy's faction at that moment, from the transition statements: the portal's faction codes are wrong for 13 % of roll-call records before 2023-11.
3. **Read.** `qwen3:8b` on Ollama reads each substantive speech without the speaker's name and faction: a stance and up to three arguments with quotes, three runs each. Code looks for every quote in the paragraph the model named, verbatim or nearly so (word alignment, similarity ≥ 0.90), and the pages show only the quotes it found.
4. **Serve.** `materialize` stores every page as JSON in PostgreSQL; a read-only minimal API serves it as it is, and a Blazor site renders it with static SSR, without scripts.

```mermaid
flowchart LR
    P["ParlaMint-UA<br/>transcripts"] --> S["Stitch<br/>speakers, debates,<br/>votes by faction"]
    R["Rada open data<br/>deputies, agenda,<br/>roll-call votes"] --> S
    S --> L["Read<br/>local LLM + quote check"]
    S --> M["Materialize<br/>pages as JSON"]
    L --> M
    M --> A["Read-only API"] --> W["Site, Blazor SSR"]
```

The pipeline is a .NET 11 CLI with one idempotent command per stage; Aspire 13 runs it next to PostgreSQL 18. The design is in [§5](#5-architecture) and [§7](#7-algorithms).

### In numbers (2026-11-27)

| What | How much |
|---|---|
| Transcripts | 433 sittings, 29.08.2019 – 10.11.2023, 27,775 speeches |
| Votes | 22,666 votes with 9.37 million roll-call records, up to 16.10.2026 |
| Pages | 3,308 bills and 465 deputies; every bill page opens in under 80 ms, p99 12 ms ([report](docs/en/reports/web-performance.md)) |
| The model's reading | 21 bills, 401 speeches × 3 runs of `qwen3:8b`, local, $0: no invalid output; of 3,039 quotes, 95.7 % found in the transcript and 4.3 % rejected and not shown ([report](eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md)) |
| Accuracy of the reading | Not measured yet: a person is reviewing the 54 speeches on 5599; gold sets come at M4 |
| Tests | 416: unit tests, and integration tests of the pipeline, the API and the site on PostgreSQL in Docker |

### Run it

You need the .NET 11 SDK, the Aspire CLI, Docker, and the ParlaMint-UA 4.0.1 corpus unpacked into `data/parlamint/` ([CLARIN.SI](http://hdl.handle.net/11356/1900)).

```bash
aspire run                         # PostgreSQL + pgvector, the API and the site at http://localhost:5290
                                   # an empty database: start "pipeline" in the dashboard (download, every stage)
aspire run --launch-profile demo   # the same, and the site shows the model's conclusions
dotnet test AskAboutRada.slnx      # needs Docker
```

The model's reading is a separate command for a local GPU with Ollama and `qwen3:8b`: `dotnet run --project src/Rada.Pipeline -- analyze --bills 5599 --runs 3 --temperature 0.7`, then `materialize`. For 5599 that is 162 calls, about an hour on a 6 GB laptop GPU. Every command and its time on the full data are in [§12](#12-running); how to show it in six minutes is in [docs/en/demo.md](docs/en/demo.md).

---

> **About this document.** Below is the design of v3. It replaces the [v2 plan](docs/en/history/v2-plan.md): it keeps its principles and corrects the assumptions that the data did not confirm.
> - The v1 prototype (Python, CrewAI) is kept in the tag `v1-prototype`.
> - The v1 audit and the knowledge map: [docs/en/analysis/v1_audit_and_knowledge_map.md](docs/en/analysis/v1_audit_and_knowledge_map.md).
> - The scripts that measured the numbers in this document: [research/spikes/](research/spikes/). Data snapshot: 2026-10-24.

## Contents

1. [What it is](#1-what-it-is)
2. [What we learned and why v3 is built this way](#2-what-we-learned-and-why-v3-is-built-this-way)
3. [Principles](#3-principles)
4. [Data](#4-data)
5. [Architecture](#5-architecture)
6. [Data model](#6-data-model)
7. [Algorithms](#7-algorithms)
8. [Answer format](#8-answer-format)
9. [Quality evaluation](#9-quality-evaluation)
10. [Repository structure](#10-repository-structure)
11. [Technologies](#11-technologies)
12. [Running](#12-running)
13. [Migrating from v1](#13-migrating-from-v1)
14. [Roadmap](#14-roadmap)
15. [Risks](#15-risks)
16. [Open decisions](#16-open-decisions)
17. [Limitations and responsible use](#17-limitations-and-responsible-use)
18. [License and attribution](#18-license-and-attribution)

---

## 1. What it is

AskAboutRada shows how the Verkhovna Rada passed specific laws and what deputies said about them.

**A bill page** covers the law's whole path, together with alternative bills, revised versions and resolutions cancelling decisions:

- **stages:** registration, first reading, second reading, adoption, signature or veto — with dates;
- **who spoke at each stage** and in what role: report, committee co-report, debate, amendment, «з мотивів голосування» ("on the motives for voting", an explanation of vote);
- **each speaker's arguments** with a verbatim quote and a link to the paragraph of the official transcript;
- **the stance in the speech** (`pro` / `con` / `conditional` / `neutral` / `unclear`) with a short rationale and a stability measure;
- **how each speaker voted** in the key votes, and how each faction voted;
- **"said ↔ voted" discrepancies** with evidence from both sources;
- **argument map:** arguments for and against, grouped, with a list of who made them.

**A deputy page:**
- speeches by bill;
- the "said ↔ voted" history;
- faction over time;
- how often the deputy voted differently from the majority of their faction (computed from votes only).

**Open questions.** For example: «Хто з опозиції виступав проти законопроєктів про мобілізацію?» ("Who in the opposition spoke against the mobilisation bills?"). An agent with access to structured tools only answers it, and every claim in the answer links to its source.

```
┌────────────────────────────────────────────────────────────────────────┐
│ № 5599  Про запобігання загрозам національній безпеці, пов'язаним      │
│         із надмірним впливом осіб… («закон про олігархів»)              │
│ Ініціатор: Президент · Альтернативні: 5599-1, 5599-2, 5599-3            │
├────────────────────────────────────────────────────────────────────────┤
│ 01.07.2021  Перше читання     за основу       275 за / 39 проти   ✔     │
│ 23.09.2021  Друге читання     13 правок · в цілому 279 / 54        ✔     │
│ 19.10.2021  12 постанов про скасування рішення    67–86 за         ✘     │
├────────────────────────────────────────────────────────────────────────┤
│ Перше читання · 8 виступів                                              │
│  ▸ Співдоповідач від комітету  [neutral · 5/5]                         │
│    «…у висновку до нього комітет ухвалив…»  ↗ стенограма, u126.p2       │
│    Голос «за основу»: За                                                │
│  ▸ …                                                                    │
└────────────────────────────────────────────────────────────────────────┘
```
*The stages, dates, vote totals and the quote are real data from the prototype. The stance, the number of agreeing runs and the vote in the speech line illustrate the format.*

---

## 2. What we learned and why v3 is built this way

### Lessons of v1

The full audit is in [docs/en/analysis/v1_audit_and_knowledge_map.md](docs/en/analysis/v1_audit_and_knowledge_map.md). In short:

- **Retrieving the top 15 similar paragraphs from the whole corpus** mixed up sittings, bills and speakers. An answer about a law passed in 2021 picked up a speech the President gave in 2022.
- **The LLM copied speaker metadata.** Hence invented IDs (`sn21`, `1`, `2`), «Невідомий спікер» ("Unknown speaker") and other people's quotes: Zelenskyi's words were attributed to Stefanchuk, a phrase of the chair to Venislavskyi.
- **The verifier did not check who a quote belonged to** and counted an empty quote as confirmed.
- **The stance had no target.** Buimister got `con` one time and `pro` another on 5599 for a speech about her own antitrust bill.

### Assumptions of the v2 plan, checked against the data

| v2 assumption | What the data showed |
|---|---|
| A complex speaker-matching stage is needed | Within ParlaMint, matching is exact (93,632 / 93,633 utterances). The link to the deputy's ID in the votes comes from the photo and from the full name with the birth date: **452 / 471, 0 conflicts** |
| Split sittings "by TEI markup, otherwise by the chair's announcements" | The TEI has no agenda markup. Only 32 % of announcements contain a bill number. Instead, the **Rada chronology** records every speech with its exact time within an agenda question: **98.7 %** of deputies' utterances match it directly, the median time difference is 0 s |
| Vote types: as a basis / as a whole / procedural | The 16,357 votes include amendments, the shortened procedure, inclusion in the agenda, resolutions cancelling a decision, repeated readings, signal votes. A vote "for" a cancelling resolution means "against the law", so without **polarity** the discrepancies would be false |
| The unit is one bill | Alternative (`N-1`…), revised (`N-д`) bills and cancelling resolutions (`N-П…`) are separate agenda questions. The 5599 family is 16 numbers: the main bill, three alternatives and 12 cancelling resolutions. The unit has to be the **"bill family"** |
| One stance per speaker across all readings | The stance can change between readings. The unit of analysis is **speaker × question** (that is, × stage) |
| Analysis on request | The corpus is static. Everything is computed in advance, and the API serves prebuilt pages |

### The main conclusion

v3 is built as a **pipeline that joins official data**, not as a retrieval system. Without a single LLM call, the prototype reconstructed the whole history of 5599:
- who spoke at each stage;
- who reported and co-reported;
- every vote, including 13 amendments and 12 resolutions cancelling the decision.

The LLM stays only where it cannot be avoided: reading a speech and picking out its arguments and stance. Code checks every conclusion it makes.

---

## 3. Principles

1. **Structure before retrieval.** An answer about a bill is built by joining official data. Semantic search is needed only for open questions.
2. **Facts before conclusions.** Votes, factions as of a date, stages, reporters' roles and dates come only from official data. The model neither guesses nor rewrites them.
3. **Code sets the order; the model is responsible only for judgement.** The LLM lives in one module (`Rada.Analysis`). Everything else is deterministic code with unit tests.
4. **Every claim has a source and a version.** Every field is tagged with its source (`rada_data`, `parlamint`, `vote`, `speech_llm`) and data snapshot. The model's conclusions also carry the model, the prompt version and the number of agreeing runs.
5. **A quote is either verbatim or absent.** The model receives only one speaker's paragraphs, so authorship is guaranteed by construction. A quote must be a fragment of the transcript after normalisation; otherwise the argument is rejected.
6. **Uncertainty is shown explicitly.** The stance `unclear` is a normal answer. Instead of a fake "confidence", the share of runs that gave the same stance.
7. **Neutral by design and by measurement.** The same rules and prompts for everyone; no motives or judgements. The speaker's name and faction are hidden from the model, and the error rate for each faction separately goes into the evaluation report.
8. **Compute in advance, serve it ready.** Analysis runs offline and is versioned and cached. Visitors do not run the LLM, except in the open-question mode, which has limits.
9. **Quality is measured and published.** The evaluation report is committed to git after every significant change. A prompt change without a new report does not pass CI.

---

## 4. Data

### Sources

| Source | What we take | Format | Coverage |
|---|---|---|---|
| [ParlaMint-UA 4.0.1](http://hdl.handle.net/11356/1900) (CLARIN.SI, CC BY 4.0) | Transcripts: utterances, paragraphs, paragraph language, timestamps, stage directions from the hall; registries of persons (full name, birth, photo, affiliations) and organisations (types, coalition and opposition over time) | TEI XML | Full corpus: 2002–2023. Locally: 433 sittings, 2019-01-15 … 2023-11-10 |
| [Rada open data](https://data.rada.gov.ua/open/data) | The chronology of consideration (speeches and votes with times, roll-call results), agenda questions with numbers and reporters, deputies of the 9th convocation, moves between factions with exact times ([`mps-trans`](https://data.rada.gov.ua/open/data/mps-trans)), bills and their passing stages | JSON / CSV / TSV | 9th convocation, 2019-08-29 → today, updated hourly; the bill registry only up to 2025-01-03 |

**Overlap period: 2019-08-29 … 2023-11-10.** That is 351 sittings, and every day has a chronology. For these years the system shows both speeches and votes. After 2023-11, votes only, until the Rada's own transcripts are added (milestone M7).

### How the sources are stitched together

```mermaid
flowchart LR
    subgraph PM["ParlaMint-UA"]
        P[person<br/>listPerson]
        U[utterance u<br/>who · time]
        S[paragraph seg]
        TL["«За-NNN»<br/>in the text"]
    end
    subgraph RD["Rada open data"]
        D[deputy<br/>rada_id]
        EV[speech event<br/>time · surname and initials]
        Q[agenda question<br/>id_question · number · reporters]
        V[vote<br/>id_event · totals]
        VR[roll-call record<br/>id_mp · faction · choice]
        B[bill<br/>passing stages]
    end
    P -- "photo_id + full name and birth date<br/>452/471, 0 conflicts" --> D
    U -- "time ±180 s + surname with initials<br/>98.7 % directly" --> EV
    EV --> Q
    TL -- "same day, number of votes for, time<br/>78.9 % unambiguous" --> V
    Q --> V
    V --> VR
    VR --> D
    Q -- "number → bill family" --> B
    U --> S
```

Measured in [`research/spikes/alignment.py`](research/spikes/alignment.py):

| Link | Result |
|---|---|
| ParlaMint person ↔ deputy | 452 of 471: 438 by both methods, 8 by name and date only, 6 by photo only; 0 conflicts |
| Deputy's utterance ↔ agenda question | 98.7 % directly, 100 % after filling gaps; time difference: median 0 s, p90 13 s |
| Chair's utterance ↔ question | 19.4 % directly, 99.9 % after filling gaps |
| «За-NNN» ↔ vote | 78.9 % unambiguous, 19.1 % ambiguous, 2.0 % unmatched |

### Data quirks to account for

- **The agenda registry is a plan.** Questions scheduled for 2021-06-29 were considered on 2021-07-01. The chronology determines what was actually considered on which day.
- **Reporters** of a group considered together (the main and alternative bills) are recorded on only one of the group's questions. So they have to be merged at the level of the bill family.
- **The stage of a vote on a bill is named by the roll-call vote's title, after the number:** «… (№5599) - за основу» ("as a basis"), «у другому читанні та в цілому» ("in the second reading and as a whole"), «повернення на доопрацювання …» ("return for revision …"), «направлення на повторне перше читання» ("sending to a repeated first reading"). The chair's phrase before «За-NNN» can be inaccurate, since it may mention another stage too: «комітет пропонує за основу і в цілому… ставлю за основу» ("the committee proposes as a basis and as a whole… I put it to the vote as a basis"). So it, like the dates in `bills_passings`, is only a fallback source. 4 votes out of 22,390 have no stage in the title.
- **Debate boundaries are fuzzy.** A deputy can talk about a bill during another question (Siumar on 5599 before it was announced). Such mentions are a separate, secondary layer, found by the bill's number or title in the text.
- **Language quirks:**
  - 1.5 % of paragraphs are in Russian;
  - the spellings «проект» / «проєкт» ("draft", old and new orthography);
  - apostrophes `'` `’` `ʼ`, quotation marks `«»` `""` `„“`;
  - stenographic noise: «За-25», «Рішення прийнято.» ("The decision is adopted.").
- **Some chronology files are in cp1251.**
- **The faction code in the roll-call results is not the faction at the time of the vote.** The portal regenerated the chronology files in 2024–2026 with the faction membership of that moment. Before 2023-11 the code is wrong for 13.3 % of roll-call records: OPZZh deputies in 2021 are recorded in groups created in 2022. The only file that was not regenerated (2021-12-23) agrees with the transition statements on 846 of 846 records. So we take the faction at the time of a vote or speech from the deputies' transition statements (`mps-trans_fr.csv`) and report the mismatches in `faction_code_mismatches.csv`.
- **The last faction membership in the statements is never closed,** even after the mandate ends. So the faction as of a date is bounded by the mandate: minister Maliuska in 2021 is «не депутат» ("not a deputy"), although he has a roll-call id.
- **The bill registry (`bills_main`, `bills_passings`) has not been updated since 2025-01-03.** 422 families considered after that date have no registry card: the title comes from the agenda.

### Snapshots and reproducibility

The `fetch` command downloads the Rada data and writes `data/manifest.json`: the URL, time, size, SHA-256, ETag and Last-Modified of each file, plus a fingerprint of the local ParlaMint copy (edition, number of files, SHA-256 of each). The portal supports conditional requests, so a repeated `fetch` downloads nothing if the data has not changed. Every build refers to the snapshot versions, so an answer can always be reproduced on the same data.

---

## 5. Architecture

```mermaid
flowchart TB
    subgraph OFF["Offline: Rada.Pipeline (CLI, every stage idempotent)"]
        F[fetch] --> IP[ingest-parlamint] & IR[ingest-rada]
        IP --> L[link-persons]
        IR --> L
        L --> A[align]
        A --> DB2[debates]
        DB2 --> VS[vote-semantics]
        VS --> AN["analyze<br/>(Rada.Analysis, LLM)"]
        AN --> VF[verify-quotes]
        VF --> DS[discrepancies]
        DS --> AM["argument-map<br/>(LLM)"]
        AM --> M[materialize]
    end
    PG[("PostgreSQL 18<br/>+ pgvector")]
    OFF <--> PG
    subgraph ON["Online"]
        API["Rada.Api<br/>prebuilt pages + search<br/>+ open-question agent"]
        WEB["Rada.Web<br/>(Blazor SSR)"]
        BOT[Rada.Bot]
    end
    PG --> API
    API --> WEB
    API --> BOT
    EVAL["Rada.Eval (Python)<br/>gold sets · baselines · reports"] <--> PG
    OL["Ollama: bge-m3,<br/>local LLMs"] -.-> AN
    CL["Cloud LLM"] -.-> AN
    OL -.-> API
```

### Build stages

| Stage | What it does | Deterministic | Idempotency key |
|---|---|---|---|
| `fetch` | Downloads the Rada data, writes the manifest | yes | ETag / Last-Modified, file SHA-256 |
| `ingest-parlamint` | Streaming TEI parsing (`XmlReader`): sittings, utterances, paragraphs with order, language and time, stage directions from the hall; persons, organisations, affiliations, relations | yes | `xml:id` |
| `ingest-rada` | Deputies, faction codes, agenda questions with reporters, chronology events, votes, roll-call records, bills, passing stages | yes | `rada_id`, `id_question`, `id_event`, `bill_id` |
| `link-persons` | ParlaMint person ↔ `rada_id` (§7.1) | yes | ID pair |
| `align` | Utterance ↔ question; «За-NNN» ↔ vote (§7.2–7.3) | yes | `xml:id` of the utterance or paragraph |
| `debates` | Bill families, stages, speeches, speech type (§7.4, §7.6) | yes | (`id_question`, person) |
| `vote-semantics` | Type and polarity of every vote (§7.5) | yes | `id_event` |
| `analyze` | Arguments and stance in a speech (§7.7) | **no** (LLM) | hash(speech text, prompt version, model, run number) |
| `verify-quotes` | Quote verification: `exact` / `snapped` / `rejected` (§7.8) | yes | `argument_id` |
| `discrepancies` | "Said ↔ voted" discrepancies (§7.9) | yes | (speech, vote) |
| `argument-map` | Grouping of arguments and a summary (§7.10) | partly | input hash |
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

- **`Rada.Api`** (ASP.NET Core, read-only): prebuilt pages, search and the open-question agent (§7.11) with limits and a cache.
- **`Rada.Web`** (Blazor, static server-side rendering): bill, deputy and search pages. It is the project's main showcase.
- **`Rada.Bot`**: a thin client of the API. It finds a bill by number or title and shows cards with buttons.

---

## 6. Data model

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

## 7. Algorithms

Each algorithm has an acceptance criterion. The target values are starting points; the first evaluation report calibrates them.

### 7.1 Person linking

1. Take `photo_id` from the ParlaMint photo URL (`static.rada.gov.ua/dep_img9/<photo_id>.jpg`) and find the deputy with the same `photo_id` in `mps09-data`.
2. Independently, find the deputy by normalised full name and date of birth.
3. If both methods give a result and the results differ, that is a conflict: no link is created, and the record goes to `data/review/unresolved_speakers.csv`.
4. If at least one method gives a result, create a link that records the method.
5. Guests and government members who are not deputies are full persons without a `rada_id`: they have speeches but no votes.

**Acceptance:** 0 conflicts; every deputy of the 9th convocation who spoke in the overlap period has a link or a row in the report for review. Prototype: 452 / 471, 0 conflicts.

### 7.2 Aligning the transcript with the chronology

1. **Utterance start time** is the last `<time when>` before the utterance. Record whether the timestamp stands immediately before it.
2. **Candidates** are «виступ» ("speech") events of the same day within ±180 s with the same "surname + initials" key (apostrophes and case normalised).
3. **Choice:** the nearest candidate under a **monotonicity constraint**: matches may not cross in time. This is dynamic programming over two sequences of one day.
4. **The utterance gets the event's `question_id`** with the method `direct`. The rest, mostly the chair, are filled from the nearest matched utterance with the method `fill`. If the neighbouring `direct` utterances have different questions, a `fill` utterance moves to the next question only when it contains an announcement of moving on to it.
5. **Mentions outside the debate:** paragraphs of other questions that contain the bill number or its normalised title are marked as `mention`.

**Acceptance:** accuracy of assigning deputies' utterances ≥ 98 % on gold set G1. Errors at question boundaries are reported separately. Prototype: 98.7 % matched directly, without the monotonicity constraint. Implementation (M1): 98.3 % matched directly, with the constraint; the rest are `fill`.

### 7.3 Vote anchors in the text

The chair's «За-NNN» ("For: NNN") paragraphs are aligned with the votes of the same day. Each pair (time, number of "for" votes) must match, and the order must be monotonic. Ambiguous cases (19 %), such as amendment marathons with identical totals, are resolved by order.

The result is `vote_events.anchor_segment_id`, the vote's place in the transcript. It gives three things:
- **the stage of the vote**, from the chair's phrase before the anchor («за основу», «в цілому», «за основу та в цілому», «повторне друге читання»: "as a basis", "as a whole", "as a basis and as a whole", "repeat second reading");
- **linking speeches to amendments** in the second reading: a speech between the announcement «правка N, Прізвище» ("amendment N, Surname") and the anchor of the vote on amendment N;
- **exact boundaries** inside long questions.

**Acceptance:** ≥ 97 % of the totals have an unambiguous pair after alignment. Implementation (M1): 97.3 % (16,192 of 16,647 in the overlap period).

### 7.4 Bill family and stages

- **`family_key`** is the base number. The role of each family member is determined from `bills_main` (type, title) and the suffix: main, alternative (`-1`, `-2`…), revised (`-д`), resolution (`-П`, `-П1`…).
- **Numbers such as `2178-10`**, where an alternative bill became the main one, are classified by the `bills_main` data, not by the suffix alone.
- **Manual corrections** live in `data/overrides/families.csv`.

**Debate stage:** `R1` (first reading), `R1W` (as a basis and as a whole), `R2` (second reading), `RR` (repeat reading), `CANCEL` (resolution cancelling the decision), `FIX` (removing inconsistencies, technical and legal amendments), `VETO` (the President's proposals). It is determined from the stages of the question's votes (§7.3, §7.5) and from `bill_passings`.

### 7.5 Vote semantics

Ordered rules over the title of the roll-call vote, and, for votes on a bill, over the stage after the number in the title («(№5599) - за основу», "as a basis"); the chair's phrase next to the anchor and the bill's passage stages are fallback sources of the stage. Each vote gets a `kind`, a `polarity` and a `rule_id`.

| `kind` | Example title | Polarity of a "for" vote towards the main bill |
|---|---|---|
| `basis` | «про проект Закону…» ("on the draft Law…") + «за основу» ("as a basis") | `+` |
| `basis_and_whole` | + «за основу та в цілому» ("as a basis and as a whole") | `+` |
| `whole` | + «в цілому» ("as a whole") | `+` |
| `amendment` | «про підтримку поправки №N…» ("on supporting amendment No. N…") | the object is amendment N |
| `cancel_resolution` | «про проект Постанови про скасування рішення…» ("on the draft Resolution cancelling the decision…") | `−` |
| `return_or_reject` | «повернення на доопрацювання» ("return for revision"), «відхилити» ("reject") | `−` |
| `repeat_reading` | «направлення на повторне перше / друге читання» ("sending for a repeat first / second reading") | `0` (neither adoption nor rejection) |
| `include_agenda`, `shortened_procedure`, `shorten_deadline`, `signal`, `procedural_other` | «включення до порядку денного», «за скороченою процедурою», «скорочення терміну підготовки», «сигнальне голосування», … ("inclusion in the agenda", "under the shortened procedure", "shortening the preparation deadline", "signal vote", …) | `0` |
| `other` | everything else | `0`; a row in `unknown_vote_kinds.csv` |

**Acceptance:**
- `other` is under 1 % of the votes in bill questions;
- accuracy ≥ 97 % on gold set G4.

For a sense of scale: in the overlap period, "shortened procedure" accounts for 1,326 votes, "inclusion in the agenda" for 605, "shortening the deadline" for 373, cancellation resolutions for 191, and repeat first reading for 131.

### 7.6 Speeches and speech types

**A speech** is all utterances of one person within one question, in transcript order, with paragraph identifiers. Its type is determined by rules, from the more specific to the more general:

| Type | Rule |
|---|---|
| `chair` | the utterance's role is `#chair`; not analysed |
| `report` / `co_report` | the person is in `question_reporters` with type D / S (through the bill family) |
| `amendment` | second reading, and the speech is linked to amendment N (§7.3) |
| `vote_motive` | the chair before it says «з мотивів голосування» ("on the motives for the vote", i.e. explanation of vote) |
| `faction_statement` | the chair gives the floor «від фракції / групи» ("on behalf of the faction / group") |
| `question` | the block of questions to the reporter |
| `discussion` | everything else |
| `procedural` | a short speech (< 25 words) without substantive markers; not analysed |

**Acceptance:** macro-F1 ≥ 0.85 on gold set G2b.

### 7.7 Speech analysis (LLM)

**Model input:**
- the bill number and title;
- the stage and the speech type;
- for `amendment`, the amendment number;
- the numbered paragraphs of the speech (`[p1] …`, `[p2] …`).

**The model does not see the speaker's name or faction.** A self-introduction at the start of a speech («Андрій Ніколаєнко, фракція „Батьківщина“…», "Andrii Nikolaienko, Batkivshchyna faction…") is masked with a regular expression. Experiment E2 checks the effect of this decision.

**The stance target** is stated explicitly: "the stance on adopting bill No. N in the version under consideration at stage S". For amendments, the stance on amendment N.

**Output** (structured, from C# types):

```json
{
  "stance": {
    "label": "pro | con | conditional | neutral | unclear",
    "target": "bill | amendment | procedure | other_bill",
    "rationale": "≤ 300 символів, лише з тексту промови",
    "evidence": ["p2", "p4"]
  },
  "arguments": [
    {
      "claim": "≤ 200 символів, своїми словами",
      "polarity": "pro | con | neutral",
      "quote": { "paragraph": "p2", "text": "дослівний фрагмент" }
    }
  ]
}
```

**Rules:**
- **Number of arguments:** up to 3 per speech.
- **`conditional`** means support with conditions («підтримаємо за основу, якщо до другого читання…», "we will support it as a basis if, by the second reading…").
- **`other_bill`** is set when the speech is actually about another bill. This is the Buimister case, which v1 got wrong.
- **Generation parameters:** temperature 0. The number of runs `k` is configurable: 3 for the full pass, 5 for evaluation.
- **The final label** is the majority vote. The `agreement` field stores the share of runs that gave the same label. A `pro` / `con` label with `agreement` < 0.6 is downgraded to `unclear`.
- **Invalid output:** one repair attempt, with the validation error message. A second failure is recorded in `analysis_runs` as an error and is not replaced with invented data.

**Prompts** are files in `src/Rada.Analysis/Prompts/` with a semantic version. The prompt hash is stored with every result.

**Models** are connected through `IChatClient` from Microsoft.Extensions.AI. Decision of 2026-10-31: **only local models through Ollama** (`qwen3:8b`; other local models for comparison in E1), at no cost. There is no cloud provider, but the abstraction allows one to be connected later. The measurement and the plan are in [docs/en/plans/m3-speech-analysis.md](docs/en/plans/m3-speech-analysis.md).

### 7.8 Quote verification

**Normalisation for comparison:**
- Unicode NFC, lower case;
- `'` `’` `ʼ` `` ` `` → `'`;
- `«` `»` `„` `“` `”` `"` → `"`;
- `–` `—` → `-`;
- whitespace is collapsed;
- leading and trailing `…` / `...` and punctuation are trimmed.

For each character of the normalised text, the corresponding position in the original is stored. This makes it possible to return exact offsets in the unchanged text.

**Algorithm:**
1. The paragraph must belong to the speech. Other paragraphs are not passed to the model, so authorship is guaranteed.
2. **`exact`:** the normalised quote is a substring of the normalised paragraph. The offsets in the original are stored.
3. **`snapped`:** word-level alignment (Smith–Waterman) with similarity ≥ 0.90 and a length ratio of 0.8–1.25. The quote is replaced with the exact fragment of the original.
4. **`rejected`:** otherwise. The argument does not make it into the answer but stays in the statistics.
5. Limits: a quote has at least 4 words and at most 300 characters; an empty quote → `rejected`.

**Acceptance:**
- 100 % of synthetic tests pass (changed apostrophes, quotation marks, whitespace, case);
- 0 false `snapped` for invented sentences and for sentences from another paragraph.

The v1 tests (`test_evidence_verification_tool.py`) carry over as the specification.

### 7.9 "Said ↔ voted" discrepancies

A discrepancy is flagged only if all the conditions hold:
1. The stance is `pro` or `con`, `target = bill`, `agreement` ≥ 0.8.
2. The vote belongs to the same family, has polarity `+` or `−`, and concerns the same or the next stage:
   - a speech at `R1` ↔ a `basis` or `basis_and_whole` vote;
   - a speech at `R2` ↔ a `whole` vote;
   - a speech at `CANCEL` ↔ a vote on the same resolution.
3. The deputy's choice is `for` or `against`.
4. The stance, with the polarity taken into account, contradicts the vote:

| Stance | Polarity `+`, choice "for" | `+`, "against" | `−`, "for" | `−`, "against" |
|---|---|---|---|---|
| `pro` | — | **discrepancy** | **discrepancy** | — |
| `con` | **discrepancy** | — | — | **discrepancy** |

**Not a discrepancy:**
- the stances `conditional`, `neutral`, `unclear`;
- the choices "abstained", "did not vote", "absent".

**A separate layer for amendments:** the author of an amendment who spoke for it ↔ their vote and their faction's vote on that amendment. This is not flagged as the author's discrepancy; it is shown as context.

**Acceptance:** precision ≥ 90 % on a manual check of all flagged discrepancies for 30 bills. If it is lower, the rules are tightened, not loosened.

### 7.10 Argument map and summary

1. **Embedding:** arguments (`claim`) with verified quotes are embedded with `bge-m3`.
2. **Clustering:** separately for each polarity within a bill family, agglomerative, by cosine distance; the threshold is tuned in experiment E6.
3. **Cluster names:** the LLM gives each cluster a neutral name based only on its arguments. A cluster stores the IDs of all its arguments and speakers.
4. **Debate summary:** built only from the cluster names, the number of arguments in each cluster and the vote results. Every sentence refers to cluster IDs, and code checks that the references exist.

### 7.11 Open-question mode

The agent loop is written by hand on top of `IChatClient`, so that the budget, tracing and reference checks stay under control.

**Tools:**
- `find_bills(query)`: full-text and vector search over titles;
- `get_bill(number)`, `get_debate(family, stage)`, `get_votes(family)`;
- `find_deputy(name)`, `get_deputy_record(rada_id)`;
- `search_speeches(query, filters)`: hybrid search, `tsv` + `pgvector` with rank fusion (RRF), filters by bill, date, faction and role.

**Limits:**
- up to 8 tool calls;
- a token limit;
- a cache keyed by the normalised question;
- rate limiting.

**References:** an answer must refer to a `segment_id` or a `vote_event_id`. Code checks that they exist, and quotes must pass §7.8. If they do not, the answer is shown with a warning.

---

## 8. Answer format

The bill page (`GET /api/bills/{number}`) is materialised JSON. The values below are placeholders.

```json
{
  "family": {
    "key": "5599",
    "main": { "number": "5599", "title": "<title>", "initiator": "Президент", "source": "rada_data" },
    "members": [
      { "number": "5599-1", "role": "alternative" },
      { "number": "5599-П", "role": "resolution" }
    ],
    "status": { "title": "Закон підписано", "date": "<date>", "source": "rada_data" }
  },
  "stages": [
    {
      "stage": "R1",
      "date": "<date>",
      "question_ids": ["<id_question>"],
      "sitting": { "date": "<date>", "source_url": "<transcript on rada.gov.ua>", "parlamint_file": "<file>" },
      "votes": [
        {
          "vote_event_id": 0, "kind": "basis", "polarity": "+",
          "at": "<time>", "for": 0, "against": 0, "abstain": 0, "not_voting": 0, "absent": 0, "adopted": true,
          "by_faction": [{ "faction": "<title>", "for": 0, "against": 0, "abstain": 0, "not_voting": 0, "absent": 0 }],
          "anchor_segment_id": "<«За-NNN» paragraph>",
          "source": "vote"
        }
      ],
      "speeches": [
        {
          "speech_id": "<id>",
          "speaker": {
            "person_id": "<ParlaMint ID>", "rada_id": 0, "name": "<full name>",
            "faction_at_debate": "<faction on the date>",
            "link": { "method": "photo+name_birth" },
            "source": "rada_data"
          },
          "speech_type": "co_report",
          "stance": {
            "label": "pro", "target": "bill", "agreement": "5/5",
            "rationale": "<rationale from the speech>",
            "model": "<model>", "prompt_version": "<version>",
            "source": "speech_llm"
          },
          "arguments": [
            {
              "claim": "<the argument in own words>", "polarity": "pro",
              "evidence": {
                "segment_id": "<paragraph id>", "quote": "<verbatim fragment>",
                "char_start": 0, "char_end": 0, "verification": "exact"
              },
              "source": "speech_llm"
            }
          ],
          "own_votes": [{ "vote_event_id": 0, "kind": "basis", "choice": "for", "source": "vote" }],
          "discrepancy": null
        }
      ]
    }
  ],
  "mentions": [{ "segment_id": "<id>", "date": "<date>", "person_id": "<id>", "source": "parlamint" }],
  "argument_map": [
    { "polarity": "con", "label": "<cluster name>", "argument_ids": ["<id>"], "speakers": ["<person_id>"] }
  ],
  "summary": { "text": "<summary>", "cluster_refs": ["<id>"], "source": "speech_llm" },
  "provenance": {
    "pipeline_version": "<semver+sha>",
    "generated_at": "<time>",
    "snapshots": { "parlamint": "<edition 4.0.1, snapshot version>", "rada": "<snapshot version from the manifest>" },
    "quotes": { "exact": 0, "snapped": 0, "rejected": 0 },
    "alignment": { "direct": 0, "fill": 0 }
  }
}
```

### What of this format exists at M2

Pages are built by the `materialize` stage (the contract is the record types in `src/Rada.Core/Pages/`, JSON in snake_case). The LLM fields (`stance`, `arguments`, `discrepancy`, `argument_map`, `summary`) and `mentions` will appear in M3–M5. The implementation differs from the example above as follows:

- **Factions** are listed once per page (`factions`: code, official name, short name, type). Everything else refers to them by code: `by_faction[].faction_code` in votes, `speaker.faction_code` in speeches. Otherwise the page of bill 2178 would grow by a third.
- **The speaker's `faction_code`** is the faction at the time of the speech, not of the vote. `null` means the person was not a deputy at that time.
- **A speech** has:
  - `excerpt`: the verbatim start of the first paragraph, up to 240 characters;
  - `alignment`: `direct` or `fill`;
  - `own_votes`: the speaker's choices in the votes that decide the bill's fate in this debate (polarity + or −), and, for a speech about an amendment, also in the vote on that amendment.
- **`provenance`** holds the pipeline version, the build time, the snapshots of both sources and the source of the factions (`mps-trans_fr`). The alignment counters have moved to the page's `alignment`.

**The deputy page** (`GET /api/deputies/{radaId}`) contains:
- factions over time (within the mandate);
- choices in votes by year;
- the «не так, як більшість фракції» ("not as the faction majority") metric, for all votes and for the votes that decide a bill's fate;
- the 50 most recent such deciding votes;
- speeches grouped by bill.

**The «не так, як більшість фракції» metric** (`FactionMajority`, rule `for_vs_not_for_among_present_v1`):
- it compares "for" with "not for" among the faction members present at the time of the vote, the deputy included;
- a majority is more than half;
- it skips votes where the deputy was absent or non-affiliated, where fewer than 5 faction members were present, and where the faction split evenly.

**Endpoints:**

| Method | Path | Returns |
|---|---|---|
| `GET` | `/api/bills?query=&limit=` | Search for bill families by number (`5599`, `№ 5599`, `5599-п3`) and by words of the title (`pg_trgm`); without a query, the recently considered ones |
| `GET` | `/api/analysed-bills?limit=` | Bill families whose speeches the language model read, the most analysed first, with the speeches and votes of their pages: the showcase of the home page |
| `GET` | `/api/bills/{number}` | The bill family page; any number in the family (`5599-1`, `5599/П`) leads to it. The ETag is the build time |
| `GET` | `/api/deputies?query=&limit=` | Search for deputies by any name they have had |
| `GET` | `/api/deputies/{radaId}` | The deputy page; the older ID of a deputy who changed her surname also leads to it |
| `GET` | `/api/deputies/{radaId}/votes?votes=all\|key&deviations=&page=&size=` | The deputy's votes, newest first, compared with the faction majority |
| `GET` | `/api/speeches/{speechId}` | The full speech: paragraphs with ParlaMint IDs, stage directions kept separately, a link to the official transcript |
| `GET` | `/api/meta` | The pipeline version, data snapshots, page counts, coverage of transcripts and votes |
| `POST` | `/api/ask` | Open-question mode (§7.11), M6 |

---

## 9. Quality evaluation

`Rada.Eval` is a Python module (uv) in `eval/`. It reads the database, computes the metrics, runs the baselines and experiments, and generates a report `eval/reports/<date>-<git sha>.md`, which is committed.

### Gold sets

| Set | What it contains | Size | How it is made |
|---|---|---|---|
| G1 `alignment.csv` | utterance → the correct agenda question | 300 utterances: stratified by year, role, method `direct` / `fill` | by hand, from the transcript and the chronology |
| G2 `stance.csv` | speech → stance, target, note | ≥ 300 speeches: stratified by faction (both coalition and opposition), stage, speech type; includes `ru` speeches | two annotators on 30 % → Cohen's κ; guide `eval/gold/GUIDE.md` |
| G2b `speech_type.csv` | speech → speech type | 200 | by hand |
| G3 `quotes/` | synthetic distortions and fabricated quotes | generated | code |
| G4 `vote_kinds.csv` | vote → kind and polarity | 200 | by hand |
| G5 `questions.yaml` | open question → expected bills, persons, citations | 40 | by hand |

**Stance is labelled in the speech itself**, not from the vote. The annotator guide has examples of the boundaries between `conditional`, `neutral` and `unclear`.

### Metrics

| Metric | What it shows | How it is computed |
|---|---|---|
| Linking coverage | share of deputy speakers with a link | linked / all |
| Alignment accuracy | the right question for an utterance | accuracy on G1, `direct` and `fill` separately |
| Vote kind accuracy | correct `kind` and polarity | accuracy on G4 |
| **Stance accuracy** | how well the model reads a speech | accuracy and macro-F1 on G2; confusion matrix |
| **Equal error rates across factions** | neutrality | error rate for each faction and on the coalition / opposition axis, with confidence intervals |
| Stability | whether the result repeats | share of speeches with the same label in k runs; Fleiss' κ |
| Quote verification | how accurately the model quotes | shares of `exact` / `snapped` / `rejected` |
| Agreement with votes | a noisy metric for the whole corpus | share of `pro` / `con` stances that match the speaker's own vote at the same stage |
| Discrepancy precision | whether the flagged discrepancies are real | manual check of a sample |
| Open questions | quality of the agent | citation precision, recall of the expected bills and persons on G5 |
| Cost and time | the price of one bill and of the whole corpus | tokens, $, seconds |

### Baselines and experiments

| ID | Question | Variants |
|---|---|---|
| E1 | Which model? | cloud vs `qwen3:8b` vs `gemma4:e4b`: quality, stability, cost, time |
| E2 | Does knowing the speaker matter? | speech with the name and faction hidden vs shown; difference in error rates across factions |
| E3 | How much context is needed? | the speech only vs + bill title and stage vs + the previous utterance |
| E4 | Does the LLM add value? | **baselines:** the most frequent class; "stance = own vote at the stage"; "stance = faction majority vote"; zero-shot NLI (a multilingual model); logistic regression on `bge-m3` embeddings, trained on labels derived automatically from votes |
| E5 | How many runs are needed? | k ∈ {1, 3, 5}: stability vs cost |
| E6 | Argument clustering threshold | manual assessment of cluster coherence |

**Why the vote baselines matter.** If the model barely beats the rule "stance = how they voted", its value lies only in the rare cases of discrepancy. Those are exactly the cases we have to measure honestly. The true accuracy comes from the manual G2 labelling. Agreement with votes is only a cheap indicator for the whole corpus, calibrated on G2.

**CI:** if a commit changes the hash of any prompt and there is no new evaluation report, the check fails.

---

## 10. Repository structure

Modules are organised by pipeline stage.

```
AskAboutRada/
├── src/
│   ├── Rada.AppHost/            # Aspire: PostgreSQL, Ollama, services, eval
│   ├── Rada.ServiceDefaults/    # OpenTelemetry, health checks, resilience
│   ├── Rada.Core/               # domain types + pure deterministic logic:
│   │                            #   linking, alignment, vote semantics,
│   │                            #   bill families, speech types, quote verification, discrepancies
│   ├── Rada.Data/               # SQL migrations, PostgreSQL access (Npgsql, COPY for bulk loading)
│   ├── Rada.Pipeline/           # CLI: fetch, ingest-*, link-persons, align, debates, …, materialize, all
│   ├── Rada.Analysis/           # the ONLY place with an LLM: prompts, structured output, runs, cache
│   ├── Rada.Api/                # ASP.NET Core, read-only + /api/ask
│   ├── Rada.Web/                # Blazor SSR: bills, deputies, search
│   └── Rada.Bot/                # Telegram client of the API
├── tests/
│   ├── Rada.Core.Tests/         # unit tests of the algorithms on fragments of real data
│   ├── Rada.Pipeline.Tests/     # integration: Testcontainers PostgreSQL + a miniature corpus
│   ├── Rada.Api.Tests/          # the API on a database built from the fixtures by all stages
│   ├── Rada.Web.Tests/          # site → API in memory → database, end to end
│   ├── Rada.Testing/            # shared: PostgreSQL container, fixtures, stages run on them
│   ├── Rada.Analysis.Tests/     # structured-output contracts, a fake IChatClient
│   └── fixtures/                # 3–5 ParlaMint sittings and the matching chronology days
├── tools/bench-pages.cs         # measures the speed of every page → docs/en/reports/web-performance.md
├── tools/screenshots.cs         # screenshots of pages at 1280 and 390 px, light and dark theme (Edge / Chrome over DevTools)
├── eval/                        # Python (uv): Rada.Eval
│   ├── pyproject.toml
│   ├── rada_eval/               # metrics, baselines, experiments, report generator
│   ├── gold/                    # G1–G5 + GUIDE.md
│   └── reports/                 # reports (in git)
├── research/spikes/             # checks on the data that back this document
├── docs/
│   ├── analysis/                # v1 audit, knowledge map, historical v1 runs
│   └── adr/                     # architecture decisions
├── data/                        # not in git: parlamint/, rada/, manifest.json, review/, overrides/
└── README.md
```

---

## 11. Technologies

| Purpose | Technology |
|---|---|
| Language and platform | C# 15, .NET 11 |
| Local orchestration | Aspire 13: AppHost, dashboard, OpenTelemetry |
| Database | PostgreSQL 18 + pgvector + pg_trgm (image `pgvector/pgvector:pg18`) |
| Database access | Npgsql (+ Pgvector), Dapper for reads, binary `COPY` for bulk loading; SQL migrations |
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

---

## 12. Running

> Below is the target interface of v3. Commands appear as the roadmap's milestones are completed.

### What works now (M2)

```bash
aspire run                                         # or: dotnet run --project src/Rada.AppHost
aspire run --launch-profile demo                   # the same, and the site shows the model's conclusions
dotnet run --project src/Rada.Pipeline -- all      # every stage below; needs ConnectionStrings__rada
dotnet test AskAboutRada.slnx                      # integration tests start pgvector:pg18 through Docker
```

| Command | What it does | Full data |
|---|---|---|
| `fetch` | Rada data → `data/rada`, `data/manifest.json` (conditional requests) | 15 s; a rerun downloads nothing |
| `migrate` | database schema | — |
| `ingest-parlamint [--force]` | registry of persons and organisations, all sittings | 433 sittings, 318,643 paragraphs — 71 s |
| `ingest-rada [--force]` | deputies, faction memberships with exact times, agenda, bills, chronology with roll-call records | 513 chronology files, 9.37 million roll-call records, 1,094 memberships — 4 min |
| `link-persons` | ParlaMint persons ↔ roll-call ids | 453 → 459, 0 conflicts — 4 s |
| `align` | utterance → agenda question; vote → «За-NNN» paragraph | 26 s |
| `debates` | meanings of votes, debates with stages, speeches with types | 32 s |
| `materialize` | faction breakdown of votes at the moment of voting; bill and deputy pages | 3,308 + 465 pages — 20 s |
| `report` | [`docs/en/reports/data-quality.md`](docs/en/reports/data-quality.md) | 6 s |
| `bill 5599 [--out file]` | the bill family page, built from the database as it is, without an LLM | 3 s |
| `sample-gold` | gold set templates in `eval/gold/` (does not overwrite) | — |
| `analyze --bills 5599 \| --set m3 \| --all` | arguments and stance of speeches by a local model, then `verify-quotes`; not part of `all` | 5599 — 54 calls, ≈ 30 min of GPU |
| `verify-quotes` | checks the quotes of all runs and recomputes the stances, without calls | seconds |
| `analysis-report [--temperature 0.7]` | report on an analysis configuration in `eval/reports/`, without calls | seconds |
| `export-review [--bills 5599]` | CSV for a manual review of the analysis in `eval/review/` (does not overwrite) | seconds |

A rerun of ingestion reads only the files whose SHA-256 has changed. Source errors and everything that needs a manual look go to `data/review/*.csv`.

In the Aspire dashboard the `postgres`, `api` and `web` resources start automatically, and `pipeline` starts with the **Start** button. The site opens at `http://localhost:5290`, the API at `http://localhost:5280` (`/api/meta`, `/openapi/v1.json` in Development).

**Page speed** is measured by `tools/bench-pages.cs`: one after another, it requests every bill page, every separate debate of the large families, every deputy, their votes, a sample of speeches and search. The result is in [`docs/en/reports/web-performance.md`](docs/en/reports/web-performance.md).

```bash
# API and site in Release against the full database, then:
dotnet run tools/bench-pages.cs -c Release -- --api http://localhost:5280 --web http://localhost:5290
```

**How pages look** is checked by `tools/screenshots.cs`: it drives the Edge or Chrome already installed on the machine through the DevTools Protocol (no downloads, no packages), captures pages in tiles at the given widths in light and dark theme, and reports content wider than the screen.

```bash
# in Git Bash: MSYS_NO_PATHCONV=1, otherwise /bills/… becomes a Windows path
dotnet run tools/screenshots.cs -- --web http://localhost:5290 --out shots home=/ bill=/bills/5599 deputy=/deputies/325
```

### Prerequisites

- .NET 11 SDK and the Aspire CLI;
- Docker Desktop or Podman;
- uv (for `eval/`);
- an API key for a cloud LLM provider (not needed if you use only local models);
- the ParlaMint-UA corpus in `data/parlamint/`. The Rada data is downloaded by the `fetch` command.

### AppHost

```csharp
// src/Rada.AppHost/AppHost.cs
var builder = DistributedApplication.CreateBuilder(args);
var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

// Not WithDataVolume(): for the "pg18" tag it mounts /var/lib/postgresql/data,
// while PostgreSQL 18+ images keep their data in a version subdirectory inside /var/lib/postgresql.
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg18")
    .WithVolume("askaboutrada-postgres-data", "/var/lib/postgresql")
    .WithLifetime(ContainerLifetime.Persistent);
var rada = postgres.AddDatabase("rada");

// Ollama in a container. If Ollama is already installed on a host with a GPU, replace this with
// builder.AddConnectionString("embeddings") and set a connection string to localhost:11434.
var ollama = builder.AddOllama("ollama")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);
var embeddings = ollama.AddModel("embeddings", "bge-m3");
var localLlm = ollama.AddModel("local-llm", "qwen3:8b");

var llmModel = builder.AddParameter("llm-model");
var llmApiKey = builder.AddParameter("llm-api-key", secret: true);
var telegramToken = builder.AddParameter("telegram-bot-token", secret: true);

var api = builder.AddProject<Projects.Rada_Api>("api")
    .WithReference(rada).WaitFor(rada)
    .WithReference(embeddings)
    .WithEnvironment("Llm__Model", llmModel)
    .WithEnvironment("Llm__ApiKey", llmApiKey);

builder.AddProject<Projects.Rada_Web>("web")
    .WithReference(api).WaitFor(api)
    .WithExternalHttpEndpoints();

// The build: long and costs money for the LLM, so it is started by hand
builder.AddProject<Projects.Rada_Pipeline>("pipeline")
    .WithArgs("all", "--data", Path.Combine(repoRoot, "data"))
    .WithReference(rada).WaitFor(rada)
    .WithReference(embeddings).WithReference(localLlm)
    .WithEnvironment("Llm__Model", llmModel)
    .WithEnvironment("Llm__ApiKey", llmApiKey)
    .WithExplicitStart();

// Evaluation (Python). The Aspire.Hosting.Python integration; check the method signature against aspire.dev for Aspire 13.
builder.AddPythonApp("eval", Path.Combine(repoRoot, "eval"), "rada_eval/__main__.py")
    .WithReference(rada)
    .WithExplicitStart();

builder.AddProject<Projects.Rada_Bot>("bot")
    .WithReference(api).WaitFor(api)
    .WithEnvironment("Telegram__BotToken", telegramToken)
    .WithExplicitStart();

builder.Build().Run();
```

A plain `aspire run` does nothing expensive and sends nothing outside. The build, the evaluation and the bot are started with the **Start** button in the dashboard.

### The pipeline on its own

```bash
dotnet run --project src/Rada.Pipeline -- fetch               # Rada data + data/manifest.json
dotnet run --project src/Rada.Pipeline -- ingest-parlamint
dotnet run --project src/Rada.Pipeline -- ingest-rada
dotnet run --project src/Rada.Pipeline -- link-persons        # → data/review/unresolved_speakers.csv
dotnet run --project src/Rada.Pipeline -- align               # → data/review/unaligned_utterances.csv
dotnet run --project src/Rada.Pipeline -- debates
dotnet run --project src/Rada.Pipeline -- vote-semantics      # → data/review/unknown_vote_kinds.csv
dotnet run --project src/Rada.Pipeline -- analyze --bills 5599 --model cloud --runs 3
dotnet run --project src/Rada.Pipeline -- verify-quotes
dotnet run --project src/Rada.Pipeline -- discrepancies
dotnet run --project src/Rada.Pipeline -- argument-map
dotnet run --project src/Rada.Pipeline -- materialize
dotnet run --project src/Rada.Pipeline -- all                 # everything in order; analyze only for what is not cached
```

### Evaluation

```bash
cd eval
uv run python -m rada_eval run --gold gold/ --experiments E1,E4,E5 --out reports/
```

### Secrets

Secrets are set with `dotnet user-secrets` in the AppHost project (`Parameters:llm-api-key`, `Parameters:telegram-bot-token`). If a value is not set, the dashboard asks for it at startup.

---

## 13. Migrating from v1

Done at M0 (branch `v3`):

1. The `v1-prototype` tag is on the last v1 commit (`a3ecffd`). Uncommitted changes from `main` (comments removed in three files) were kept in `git stash`, not discarded.
2. `results/deoligarchization/` was moved to [`docs/v1-runs/`](docs/v1-runs/) as the "before" artifact.
3. The v1 application was removed: the Python code in `src/`, `tests/`, `migrations/`, `knowledge/`, `scripts/`, `Dockerfile`, `docker-compose.yml`, `pyproject.toml`, `uv.lock`. The CrewAI reference in `AGENTS.md` was replaced with the v3 rules.
4. The v2 plan was moved to [`docs/en/history/`](docs/en/history/), and this document became `README.md`.
5. `.gitignore` was updated for .NET.

Still ahead:
- **M3:** bring over the tests in `test_evidence_verification_tool.py` from the `v1-prototype` tag into `Rada.Core.Tests` as a specification (quote verification).
- **After the first full v3 build:** delete `backup_rada.sql` (7.1 GB). The schema has changed, and the embeddings in it were computed with E5 prefixes.
- **Any time:** the local `.venv/` and `.env` from v1 are no longer needed (`.venv` contains `uv`, which `eval/` will need until uv is installed globally).

What carries over from v1 as ideas rather than code:
- the parsing logic for `listPerson` / `listOrg`;
- batch vectorisation that falls back to single requests on failure, with an `is_failed` flag;
- handling of a response wrapped in a markdown code block.

---

## 14. Roadmap

> **The current goal (2026-11-27) is the MVP:** a proof of concept to show at an interview, on bill 5599 — [docs/en/plans/mvp.md](docs/en/plans/mvp.md). M0–M3 below are done apart from the manual review of 5599, which is step S3 of the MVP; M4–M7 come after the MVP.

The targets are starting values; the first evaluation report calibrates them.

### M0. Foundation ✅
- [x] The `v1-prototype` tag, repository cleanup (§13)
- [x] .NET solution: `Rada.AppHost`, `Rada.ServiceDefaults`, `Rada.Core`, `Rada.Data`, `Rada.Pipeline` + test projects
- [x] Database schema (migration `0001_initial`) and a migrator that verifies checksums; CI (build + tests)
- [x] `fetch` + `data/manifest.json` with conditional requests (ETag / Last-Modified)

**Done when:** `aspire run` brings up PostgreSQL, `fetch` creates the manifest, CI is green.
Checked locally: PostgreSQL 18.6 + pgvector from the AppHost, `migrate` creates 21 tables, 27 tests pass. CI will run after the branch is first pushed.

### M1. Data without an LLM (code ready; manual labelling left)
- [x] Fixtures: both sittings of 2021-07-01 and 2021-09-23 and those days of the chronology (5599, first and second reading)
- [x] `ingest-parlamint`, `ingest-rada`: incremental by file SHA-256, `--force` rereads everything
- [x] `link-persons`, `align` (with the monotonicity constraint), vote anchors
- [x] Bill families, stages, vote semantics, speeches and speech types (`debates`)
- [x] Data-quality report ([`docs/en/reports/data-quality.md`](docs/en/reports/data-quality.md)), gold set templates (`sample-gold`)
- [ ] Manual labelling of the gold sets G1, G4, G2b ([`eval/gold/`](eval/gold/))
- [x] **Milestone:** the facts about 5599 (`bill 5599`) match the manual trace (§2): 8 speakers at the first reading, 4 votes on 01.07.2021, 13 amendments and «в цілому» ("as a whole") on 23.09.2021, 12 resolutions cancelling the decision on 19.10.2021

**Done when:**
- 0 linking conflicts — **done:** 453 persons → 459 roll-call ids;
- `other` < 1 % of votes in the period with transcripts — **done:** 0.6 %;
- ≥ 97 % of the «За-NNN» tallies are tied to votes — **done:** 97.3 %;
- G1 ≥ 98 % for deputies' utterances, G4 ≥ 97 %, G2b macro-F1 ≥ 0.85 — **waiting for labelling**.

The share of direct matches for deputies' utterances is 98.3 %, below the prototype's 98.7 %. That is the price of monotonicity: the prototype counted matches that cross each other in time, and such utterances now take their question from their neighbours (`fill`). So the criterion is accuracy on G1, not the share of `direct`.

### M2. Web demo of facts ✅
- [x] The faction at the moment of a vote or speech comes from the transition statements (`mps-trans_fr.csv`), not from the codes in the roll-call results, which are wrong for 13.3 % of votes before 2023-11 (§4)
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
- details are in [`docs/en/reports/web-performance.md`](docs/en/reports/web-performance.md).

**Caveats:**
- families with more than 150 votes or speeches (16 of 3,308) show each debate as a separate page: on a single page, 2178 would be 9 MB of HTML;
- a static export for a public demo is deferred to M7 (§16): the site has no state and no JS, so an export is a crawl of all URLs.

**Visual check** (`tools/screenshots.cs`, 1280 and 390 px, light and dark theme, 9 pages): fixed empty CSS when started from `bin/` outside Development, 404 pages without the header, tables overflowing on a phone (up to 798 px on a 390 px screen), words run together and numbers broken across lines. Now none of the checked pages is wider than the screen.

### M3. Speech analysis
Design: [docs/en/plans/m3-speech-analysis.md](docs/en/plans/m3-speech-analysis.md) — structure, prompt, schema, masking, cache, migration, commands, quote verification, tests and measurements of the local model. Order of work: [docs/en/plans/m3-implementation.md](docs/en/plans/m3-implementation.md). Decision of 2026-10-31: local models only.

- [x] `Rada.Analysis`: prompt v2 (v1 + an edit that halved the rejected quotes; M3 design §1), structured output, k runs, cache
- [x] Quote verification (§7.8) with the v1 tests as the specification
- [x] A run on 5599 and 20 bills on different topics (2026-11-17: 401 speeches × 3 runs, `qwen3:8b`, T = 0.7; 0 % invalid, 4.3 % of quotes rejected; report: [eval/reports/](eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md))
- [ ] Manual review of 5599 by the user — [eval/review/](docs/en/manual-review.md)

**Done when:** `rejected` ≤ 5 %, invalid structured output ≤ 1 %, the manual review of 5599 finds no gross errors.

### M4. Measurement
- [ ] `eval/` (Python): metrics, baselines, E1–E5
- [ ] G2: ≥ 300 speeches, a second annotator on 30 %, κ
- [ ] **Milestone:** the first report in `eval/reports/` with stance accuracy, equal error rates across factions, stability and cost; a decision on the model for the full pass

### M5. Discrepancies and the full pass
- [ ] A full `analyze` of all bills in the overlap period
- [ ] Discrepancies (§7.9) with a manual check; argument map and summaries (§7.10)

**Done when:** discrepancy precision ≥ 90 % on a checked sample.

### M6. Open questions and the bot
- [ ] Paragraph embeddings, hybrid search
- [ ] The agent (§7.11), G5
- [ ] `Rada.Bot`

**Done when:** citation precision ≥ 95 % on G5.

### M7. Publication and beyond
- [ ] A public demo: a static export of the pages or a deployment through Aspire
- [ ] Scheduled updates of the Rada data; votes after 2023-11 without speeches
- [ ] Rada transcripts (`stenogram_mon-skl9`) as a second source of speeches after 2023-11
- [ ] An English interface based on ParlaMint's machine translation

---

## 15. Risks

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

## 16. Open decisions

These decisions are written up as ADRs in `docs/adr/` when they become necessary.

1. **A cloud LLM provider for the main pass.** Decided on 2026-10-31: not needed, local models only (a pet project, no spending). E1 compares local models with each other.
2. **Public demo: static export or a server.** A static site is free and fast, but has no open questions. A server has them, but with costs and limits. Decided at M2: neither for now, the decision moves to M7. The site is already stateless, with no JS and no forms apart from the GET search, so a static export will be a crawl of all URLs.
3. **A second source of transcripts after 2023-11.** The Rada transcripts need their own parser. Alignment with the chronology works the same way if they have timestamps; this needs checking.
4. **Lemmatisation for full-text search.** Options: `simple` + `pg_trgm` (to start), lemmas from the linguistically annotated version of ParlaMint-UA (`.ana`), or a lemmatiser of our own.

---

## 17. Limitations and responsible use

- **Stance in a speech is not the same as a vote.** A deputy may criticise a bill and still vote for it because of amendments, a compromise or party discipline. A discrepancy is a fact to check, not an accusation.
- **The model can be wrong.** Stance in a speech is the model's conclusion. So every conclusion comes with a quote and the share of runs that agree, and quality is published in the evaluation reports.
- **The system does not attribute motives.** It shows only what was said and how the vote was cast.
- **Errors in the data are possible**, both in the transcripts and in the alignment. Unlinked speakers get neither a faction nor votes. Utterances assigned automatically are marked as such.
- **The same rules for everyone.** No settings or prompts that concern particular factions or persons. The model does not see who is speaking.
- **An error about a specific deputy takes priority.** Report a wrong quote, faction or vote through an issue labelled `data-error`, with a reference to the `segment_id` or `vote_event_id`.

---

## 18. License and attribution

- **Code:** MIT, see [LICENSE](LICENSE).
- **Transcripts:** the ParlaMint-UA 4.0.1 corpus, CLARIN.SI, [CC BY 4.0](http://creativecommons.org/licenses/by/4.0/), handle [11356/1900](http://hdl.handle.net/11356/1900). Attribution is required when you use it.
- **Deputies, agenda, chronology, votes, bills:** [the open data portal of the Verkhovna Rada of Ukraine](https://data.rada.gov.ua/open/data). The data can be used freely with a reference to the source.
