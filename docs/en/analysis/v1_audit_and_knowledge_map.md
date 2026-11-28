**English** · [Українська](../../uk/analysis/v1_audit_and_knowledge_map.md)

# AskAboutRada: v1 audit and knowledge map

> Audit date: 2026-10-24. Code: `main` @ `a3ecffd` (uncommitted changes only remove comments).
> Data: a local copy of ParlaMint-UA 4.0.1 in `data/parlamint/`. All numbers below were computed by scripts over these files, not taken from documentation.
> Rada open data was downloaded to `data/rada/` (snapshot 2026-10-24) by the script [`research/spikes/download_rada_open_data.sh`](../../../research/spikes/download_rada_open_data.sh). The scripts for the checks are in [`research/spikes/`](../../../research/spikes/).

---

## 0. In brief

1. **The idea is strong and has a rare advantage.** For a parliament there are official facts (roll-call votes, factions on a date, the register of bills) against which a model's conclusion can be checked. v1 did not use this advantage.
2. **v1's main mistake is the wrong unit of retrieval.** To the question "who said what about bill N", v1 returns the top 15 semantically similar paragraphs from the whole corpus. The answer mixes sittings, bills and even speakers.
3. **The LLM does the code's job.** The model copies IDs and speaker metadata from the prompt, and an intermediary agent "verifies" the quotes. Hence the invented IDs (`sn21`, `1`, `2`), «Невідомий спікер» ("Unknown speaker") and quotes attributed to the wrong people.
4. **The data is better than v1 assumed.** 93,632 of 93,633 utterances are linked exactly to a person in `listPerson.xml`. The faction on the date of a speech is determined unambiguously for more than 99.9 % of deputies' utterances, so fuzzy speaker search is not needed.
5. **The real difficulties that neither v1 nor the v2 plan noticed:**
   - ParlaMint-UA has no agenda markup;
   - only 32 % of the chair's announcements contain a bill number;
   - debate boundaries are fuzzy;
   - votes have polarity: a vote "for" a resolution cancelling the decision means "against the law";
   - the second reading is a vote on amendments, not on the whole bill.
6. **Rada open data removes most of these difficulties.** The chronology records every speech and every vote with its exact time, within an agenda question:
   - **98.7 %** of deputies' utterances in the transcripts match a "speech" event in the chronology (median time difference: 0 s);
   - ParlaMint persons are linked to the deputy IDs in the votes **without a single conflict**.

   Splitting sittings into debates becomes a data join, not a heuristic (§6.2).

---

## 1. The idea

**The user's question:** what deputies said about a bill and how they voted on it.

**For whom:** journalists, analysts, researchers, voters.

**Value:** any claim can be traced to a paragraph of the official transcript and to a roll-call vote.

**What public tools lack.** The Rada website shows votes, while the transcripts are continuous text with no structure by bill. Matching "said ↔ voted" by hand takes hours.

**The risk of the idea:** if the system is wrong about a specific person, it does harm. So accuracy and transparency are part of the product here, not an optional extra.

---

## 2. What the v1 README declares and what is actually implemented

| The v1 README claims | What the code actually does |
|---|---|
| 3 agents: Researcher, Metadata Integrator, Legal Analyst | 2 agents: `legal_analyst` and `fact_checker`. Retrieval runs in `@before_kickoff` without an agent ([crew.py:81](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/crew.py#L81)) |
| Tools `SemanticSearchTool`, `ChronologicalContextTool`, `RelationalMetadataTool`, `JSONSchemaValidator` | Deleted in `e3ec4d4`. What remains is `EnrichedSearchTool` (called as an ordinary function) and `EvidenceVerificationTool` |
| BM25 fallback | `ts_rank` with the `simple` configuration (no morphology), then `ILIKE` over tokens with a constant "similarity" of 0.1 ([repository.py:345](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/infrastructure/etl/repository.py#L345)) |
| Analysis of reactions in the chamber (`<desc>(Оплески)</desc>`) | The parser keeps neither `<vocal>` nor `<note>`: they are not in the database |
| Telegram + Whisper | There is no Whisper |
| Regression Pack of 20 queries + RAGAS | Does not exist. The "regression" tests validate 9 saved JSON files |
| `role`: `chair` / `regular` | `speaker.role` is taken from the affiliation (`member`). The utterance's role was renamed to `utterance_role`, and it never reaches the answer |
| `confidence_score` as confidence | The mean cosine similarity of the top 5 retrieved paragraphs. The bot shows it as «Впевненість аналізу: 90%» ("Analysis confidence: 90%") |
| The faction is determined with `session_date` taken into account | **Any** affiliation valid on the date is taken, the one with the latest `from_date`: it can be «Верховна Рада України» (the Verkhovna Rada of Ukraine), a party or the government. In run 1 Stefanchuk's faction is «Верховна Рада України» |

---

## 3. The actual v1 flow

```mermaid
flowchart TD
    Q[User query] --> H["HyDE: the LLM writes a 'speech'<br/>(gpt-4o, +1 call)"]
    Q --> E1[embed the query, bge-m3]
    H --> E2[embed the HyDE text]
    E1 --> AVG[mean of the two vectors]
    E2 --> AVG
    AVG --> KNN["pgvector: top 30 over the WHOLE corpus<br/>→ drop the chair's procedural utterances<br/>→ ≤2 per speaker → 15"]
    KNN -->|max sim < 0.5| KW["ts_rank 'simple' / ILIKE"]
    KNN --> CTX["±2 paragraphs of context<br/>(3 queries per segment)"]
    KW --> CTX
    CTX --> META["speaker metadata:<br/>exact ID → ILIKE on the surname"]
    META --> PRE["preprocessing:<br/>sitting = the most frequent among the hits<br/>bill_id = the first number the regex finds<br/>confidence = mean similarity"]
    PRE --> LA["agent legal_analyst (gpt-4o, t=0.4)<br/>gets all segments as a JSON string in the prompt,<br/>copies the speakers' metadata into the answer"]
    LA --> G1{"guardrail:<br/>≥5 speakers, unique,<br/>IDs not numeric"}
    G1 -->|no| LA
    G1 -->|yes| FC["agent fact_checker:<br/>'call the tool exactly once,<br/>return the result unchanged'"]
    FC --> VT["EvidenceVerificationTool<br/>(segments from a module-level global variable)"]
    VT --> G2{guardrail: schema}
    G2 --> OUT[API / Telegram]
```

One query takes 3 to 8 LLM calls: HyDE, the analyst (plus retries if the guardrail rejected the answer) and the verifier agent (up to 3 iterations).

---

## 4. Defects

### A. Correctness of the result

| # | Defect | Consequence | Where |
|---|---|---|---|
| A1 | A global top-k instead of the debate on a specific bill | Paragraphs from 2–4 different sittings; speeches about other bills; a 2022 speech by the President in an answer about a law passed in 2021 | [enriched_search_tool.py](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/tools/enriched_search_tool.py), [repository.py:161](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/infrastructure/etl/repository.py#L161) |
| A2 | The LLM copies speaker metadata from the JSON in the prompt | Invented IDs (`sn21` taken from a photo URL; `1`, `2`, `3`), «Невідомий спікер» ("Unknown speaker"), «Не вказано» ("Not specified") | [tasks.yaml](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/config/tasks.yaml) |
| A3 | The verifier does not check a quote's authorship: that the segment belongs to the very speaker it is attributed to | Runs 1–3 attribute Zelenskyi's words to Stefanchuk; run 1 attributes a phrase of the chair to Venislavskyi. The check lets this through | [evidence_verification_tool.py:97](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/tools/evidence_verification_tool.py#L97) |
| A4 | A threshold of 0.72 on the longest common block; an empty quote counts as confirmed; no normalisation of apostrophes and quotation marks | Up to 28 % of a quote can be invented; `""` passes the check | [evidence_verification_tool.py:35](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/tools/evidence_verification_tool.py#L35) |
| A5 | The guardrail "at least 5 speakers" and the instruction "6–8 speakers" | The model is pushed to add irrelevant people (Goodhart's law). After the verifier there may be fewer than 5 speakers, but the second guardrail does not check this | [crew.py:29](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/crew.py#L29) |
| A6 | `document_context` = the most frequent sitting among the hits; `bill_id` = the first number found by a regex, including in neighbouring utterances | The document context does not match the quotes. In run 9 the sitting is 2021-07-13 (on antitrust), and `bill_id` = `null` | [preprocessing.py](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/preprocessing.py) |
| A7 | Faction: a JOIN with all affiliations, with no filter by organisation type or role | «Фракція: Верховна Рада України» ("Faction: Verkhovna Rada of Ukraine") | [repository.py:19](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/infrastructure/etl/repository.py#L19) |
| A8 | The prompt demands to "uncover hidden motives, faction interests"; temperature 0.4 | Contradicts neutrality and grounding, invites speculation | [agents.yaml](https://github.com/pflofif/AskAboutRada/blob/v1-prototype/src/askaboutrada/config/agents.yaml) |
| A9 | The stance has no defined target: `pro`/`con` relative to the query text, not to the bill, a version or a reading | On 2021-07-13 Buimister defends her own alternative bill on **antitrust**, not 5599. Runs 6–8 give her `con`, run 9 gives `pro` | — |

### B. Reliability and security

| # | Defect | Consequence |
|---|---|---|
| B1 | `_current_segments` is a module-level global variable, while the API runs up to 4 crews in parallel (the bot up to 2) | Parallel requests overwrite each other's segments, and quotes are checked against someone else's data |
| B2 | Every request: `asyncio.run` in a thread → a new event loop → a new asyncpg pool (up to 10 connections) that is never closed. After GC, `id(loop)` can coincide with that of a new loop and return the pool of a dead loop | Leaking connections and intermittent `another operation in progress` errors |
| B3 | Telegram HTML is built without `html.escape`; the user is shown the exception text | A quote with `<` or `&` breaks sending; internal details leak out |
| B4 | `POST /etl/reindex-all` without authentication | Anyone can start reindexing |
| B5 | A synchronous GET that waits 30–90 s for the LLM to work: no queue, no timeouts and no cache of finished answers; `detail=str(exc)` | Poor behaviour under load, leaking details |
| B6 | The `fact_checker` agent passes a large JSON as a tool argument and then "returns it unchanged" | A non-deterministic intermediary in a deterministic step: the LLM can truncate or change the JSON |

### C. Data and ETL

| # | Defect |
|---|---|
| C1 | The parser does not keep the paragraph language (`xml:lang`, 4,872 `ru` paragraphs), timestamps (`<time when>`, 66,216), reactions in the chamber (`<vocal>`, 3,036), notes (`note type="narrative/comment"`), or the sequence numbers of utterances and paragraphs. Order can be restored only through `BIGSERIAL` |
| C2 | `' '.join(seg.itertext())` inserts spaces between nested elements, so the text in the database can differ from the original. This hurts exact quote verification |
| C3 | There is no table of organisations with their types; `org_name` is denormalised into affiliations; the `coalition` / `opposition` / `renaming` relations from `listOrg` are not loaded |
| C4 | `search_speaker_by_name_fragment` (its second level is the surname alone via `ILIKE`) is not needed (see §6.2) and can return a namesake |
| C5 | For `bge-m3` the prefixes `query: ` / `passage: ` are added; this is an E5 convention, and bge-m3 does not need them. A paragraph is embedded without the speaker's name, the date or the topic |
| C6 | The fallback full-text search on `to_tsvector('simple')` without lemmatisation is almost useless for Ukrainian morphology |
| C7 | N+1: for each of the 15 segments, 3 sequential database queries |

### D. Engineering hygiene

| # | Defect |
|---|---|
| D1 | The README instructions do not work: the container is called `postgres`, while the README uses `rada_postgres`; Postgres is published on port 5433, while the default `DATABASE_URL` points to 5432; the `Dockerfile` runs `python -m src.main`, although the imports expect `src` to be on `sys.path` |
| D2 | `Settings` requires `BOT_TOKEN`, `MODEL`, `API_BASE`, `APP_ENV` even for ETL. The model is hard-coded as `openai/gpt-4o` in `crew.py`, although there is `settings.model` |
| D3 | Dependencies: the `asyncio` 4.0.0 package from PyPI (the standard library does not need it, and it can shadow the standard module); unused `langchain-community`, the full `llama-index`, `llama-index-llms-ollama`, `openinference-*` |
| D4 | Leftovers of the CrewAI template in `main.py` (`train`, `test`, `run_with_trigger` with `topic` / `current_year`) |
| D5 | `_run_crew` is duplicated in the API and in the bot |
| D6 | 34 tests, 12 of which validate static JSON files. There are no tests of the TEI parser, SQL or retrieval |
| D7 | The `ankane/pgvector:latest` image is outdated; the current one is `pgvector/pgvector` |

---

## 5. Evidence: 9 runs of the query «законопроект 5599 про олігархів деолігархізація» ("bill 5599 on oligarchs deoligarchisation")

| Run | Speakers | Sittings in the quotes | What is wrong |
|---|---|---|---|
| 1 | 3 | 3 | IDs `sn21`/`sn2`/`sn88` taken from photo URLs; arguments in English; Zelenskyi's quote attributed to Stefanchuk; a phrase of the chair («Ставлю питання про прийняття у другому читанні…», "I put to the vote the adoption in the second reading…") attributed to Venislavskyi; faction «Верховна Рада України» |
| 2–3 | 3 | 3 | Maliuska twice, with different stances (`pro` and `neutral`); Zelenskyi's quote attributed to Stefanchuk |
| 4 | 4 | 3 | IDs `1`–`4`; three «Невідомий спікер» ("Unknown speaker") |
| 5 | 4 | 2 | IDs `1`–`4`; «Не вказано» ("Not specified"); Maliuska twice under different IDs |
| 6 | 4 | 3 | Zelenskyi (a guest; a speech of 2022-07-28, a year after the law was passed); Buimister `con` on the strength of a speech about another bill; an announcement by the chair, Razumkov, got into the analysis as `neutral` |
| 7–8 | 6 / 5 | 4 | The same as in run 6, plus Siumar (see below) and Stefanchuk with a resolution of 2021-10-19 |
| 9 | 6 | 4 | Buimister's stance changed to `pro`; the document's sitting is 2021-07-13 (antitrust); `bill_id` = `null` |

**What a manual check against the XML shows:**

- **How 5599 was actually debated** in the local corpus:
  - 2021-07-01 — first reading. The chair announced the question **by its title**, without the number; Maliuska was the reporter, the committee co-reported (Zavitnevych), the alternative 5599-1 was mentioned;
  - 2021-09-23 — second reading: hundreds of amendments, then "as a whole";
  - 2021-09-24 — correction of the transcript;
  - 2021-10-19 — resolutions cancelling the decision (5599-П1…П3);
  - 2021-11-03 — elimination of inconsistencies.
- **The committee's co-report and the factions' speeches at the first reading** did not get into a single run. The second reading is not represented by a single real speech.
- **Siumar (u100, 2021-07-01) talks about 5599 *before* the chair announced it** (u101). A debate is not confined to the span between two announcements.
- **Only the reporter had a stable stance across all runs.** The number of speakers varied from 3 to 6.

---

## 6. Knowledge map

### 6.1 Domain: how the Rada passes laws

```mermaid
flowchart LR
    R["Registration<br/>No. N; alternatives N-1, N-2"] --> C["Committee<br/>opinion; revised N-д"]
    C --> P1{"First reading"}
    P1 -->|as a basis| P2["Second reading<br/>table of amendments,<br/>votes on amendments"]
    P1 -->|"as a basis and as a whole<br/>(shortened procedure)"| ADOPT
    P1 -->|reject / repeat| C
    P2 -->|as a whole| ADOPT[Adopted]
    ADOPT --> BLK{"Resolution cancelling<br/>the decision (N-П, N-П1…)"}
    BLK -->|rejected| SIGN[Signed by the President]
    BLK -->|adopted| P2
    SIGN -->|veto, proposals| P2
    ADOPT --> FIX["Elimination of inconsistencies,<br/>technical and legal revision"]
```

**Time structure.** Convocation (IX: since 2019-08-29, continuing under martial law) → session → plenary sitting. The `-m0` / `-m1` suffix in ParlaMint is the number of the sitting on that day.

**Roles in a debate:**
- the chair (`#chair`);
- the reporter: the initiator, a minister or the President's representative;
- the co-reporter from the committee;
- speeches on behalf of factions and groups;
- the debate;
- «з мотивів голосування» ("on the motives of the vote", i.e. explaining one's vote);
- authors of amendments;
- guests (`#guest`: the President, the Prime Minister, officials). Guests do not vote.

**Types of votes and their polarity relative to the bill:**

| What is voted on | Polarity of "for" |
|---|---|
| As a basis; as a basis and as a whole; as a whole | `+` |
| A resolution cancelling the decision to adopt; rejection | `−` |
| An amendment | the target is the amendment, not the bill |
| Inclusion in the agenda; shortened procedure; extending the sitting; ranking vote | procedural, does not reflect a stance on the substance |

**Factions and groups of the IX convocation** (per `listOrg`): Servant of the People, European Solidarity, Batkivshchyna, Holos, OPZZh (until 2022-05-12), deputy groups, non-affiliated. `listOrg` holds coalition and opposition relations over time. Membership changes: for example, Buimister left the Servant of the People faction on 2021-10-19.

**Stance in a speech ≠ vote.** Discrepancies are shaped by faction discipline, amendments between readings, compromises, voting "as a basis" followed by criticism. A discrepancy is a fact to check, not an accusation.

### 6.2 Data

#### ParlaMint-UA 4.0.1 (CLARIN.SI, CC BY 4.0, handle `11356/1900`)

| Measure | Value |
|---|---|
| Full corpus (per `ParlaMint-UA.xml`) | 2,414 sittings, 2002–2023, 429,437 speeches, ~42.0 million words |
| **Local copy** | **433 sittings, 2019-01-15 … 2023-11-10** (the end of convocation VIII and convocation IX up to November 2023): 2019 — 136, 2020 — 89, 2021 — 112, 2022 — 52, 2023 — 44 |
| Utterances (`<u>`) | 93,633: `#chair` 46,487, `#regular` 46,477, `#guest` 669 |
| Paragraphs (`<seg>`) | 318,643 (~7.59 million words): `uk` 313,771, `ru` 4,872 |
| Distinct speakers | 861 |
| Timestamps `<time when>` | 66,216 |
| Paragraphs with a vote tally («За-NNN», "For: NNN") | 23,303 |
| Reactions in the chamber (`<vocal>`) | 3,036 |
| Agenda structure | **none**: one `div type="debateSection"` per file |
| The chair's announcements of moving to a question | 3,212: with a bill number — 1,042 (32 %), with the title only — 1,061 (33 %), with neither number nor title — 1,109 (35 %) |

**Structure of a sitting file:**

```
TEI
├── teiHeader
│   ├── meeting: term=9, session, sitting=YYYY-MM-DD
│   └── sourceDesc/bibl/idno[@subtype=parliament] → URL of the official transcript on rada.gov.ua
└── text/body/div[@type=debateSection]
    ├── note[@type=speaker|time|narrative|comment|date]
    └── u[@xml:id, @who=#FullName.BirthYear, @ana=#chair|#regular|#guest]
        ├── seg[@xml:id, @xml:lang=uk|ru]   ← paragraph; this is where «За-25» ("For: 25") and «Рішення прийнято.» ("Decision adopted.") occur
        ├── note/time[@when]
        └── vocal/desc                      ← «Оплески» ("Applause"), «Шум у залі» ("Noise in the chamber")
```

**`listPerson.xml`**: 2,617 persons:
- full name (in Ukrainian and in Latin script), date of birth (missing for 158), sex;
- a photo with a URL `static.rada.gov.ua/dep_imgN/...`: the prefix depends on the convocation, for example `dep_img9/d223_1.jpg`;
- `idno` (Wikipedia, Facebook);
- affiliations with dates and roles: `member` 7,764, `representative` 2,097, `minister` 352, `deputyMinister` 315, `deputyHead` 82, `head` 51;
- comments `[source=data.rada.gov.ua]`: the corpus is already partly built from Rada data.

**`listOrg.xml`**: 151 organisations: 78 parties, 70 parliamentary groups and factions, the Verkhovna Rada, the Cabinet of Ministers. 82 relations: `renaming` 25, `coalition` 20, `representing` 19, `opposition` 18.

**Taxonomies:** speaker types (`chair` / `regular` / `guest`), subcorpora (`reference` / `covid` / `war`), sitting types, affiliation roles.

**Linking quality within the corpus** (computed over all 433 files):

| Measure | Value |
|---|---|
| `u@who` found in `listPerson` | 93,632 / 93,633 (one utterance has no `who`) |
| `#regular` utterances: a deputy with **exactly one** faction on the date | 40,317 (another 1,334: a deputy who at the same time held a government post) |
| A deputy with no faction or group on the date | 3,024 (+ 11) |
| Not a deputy, a government post | 1,784 |
| Ambiguous (several factions on the date) | 6 |

#### Rada open data (data.rada.gov.ua, snapshot 2026-10-24 in `data/rada/`)

The portal's terms of use: the data may be freely copied, published and combined with other data, with a reference to the source. The IX convocation datasets are updated hourly, so the snapshot must be pinned (date + MD5) in an answer's provenance.

| Dataset (slug) | File | What it gives |
|---|---|---|
| `chron_ppz-skl9` | `ppz/chron-json/DDMMYYYY.json` (513 days) | **Chronology:** day → question (`id_question`, start time) → events with exact times: `type_event` 8 = speech (`name_event` = «Разумков Д.О.»), 0 = vote, 1 = registration. For votes: `id_event`, totals (`for`, `against`, `abstain`, `not_voting`, `absent`, `presence`, `total`) and by name `result_by_name[{id_mp, faction, result}]` with the faction **at the moment of the vote** |
| `agendas_ppz-skl9` | `ppz/dict/agendas_9_skl.json` | Agenda questions: `id_question`, `number_question` (the registration number, for example `5599-П3`), `init_question` (Д / П / У / Б), `name_question`, reporters `reporter_question[{type_reporter D/S, who_reporter, name_reporter}]` |
| `plenary_vote_results-skl9` | `ppz/plenary_vote_results-skl9.tsv` | The same votes as a flat table; `results` = `id_mp:фракція:голос` (deputy id, faction, vote) joined with `\|` |
| `plenary_event_question-skl9`, `plenary_reporter_question-skl9`, `plenary_agenda-skl9` | CSV / JSON | Flat slices of the chronology, reporters and agenda |
| `factions_ppz-skl9`, `mps_ppz-skl9` | `ppz/dict/factions.json`, `mps.json` | Codes of factions and groups (0 = non-affiliated, 1 = Servant of the People, …, 11 entries); `id_mp` → full name |
| `mps-data_skl9` | `mps/mps09-data.json` | 471 deputies: `rada_id` (= `id_mp`), `photo_id` (`d11_1`), `birthday`, `full_name`, `date_begin` / `date_end`, party, constituency |
| `bills_main-skl9`, `bills_passings-skl9` | `zpr/…` | 12,610 bills (number, title, type, registration date, initiator, current stage) and the history of their passage (`Прийнято за основу` ("adopted as a basis"), `Закон прийнято` ("law adopted"), …) |
| `stenogram_mon-skl9` | not downloaded | Official transcripts: the way to extend coverage beyond 2023-11-10 |

**Vote codes** (`readme.txt`): 0 — absent, 1 — for, 2 — against, 3 — abstained, 4 — did not vote, 5 — present (for registration).

Votes are available up to October 2026, while the local ParlaMint copy ends on 2023-11-10. The common period for the IX convocation is **2019-08-29 … 2023-11-10**: 351 sitting files, each with a day in the chronology.

#### Keys for stitching the sources (measured in `research/spikes/alignment.py`)

| From | To | Key | Result |
|---|---|---|---|
| `u@who` | a person in `listPerson` | exact `xml:id` | 93,632 / 93,633 |
| a ParlaMint person | a deputy (`rada_id` = `id_mp`) | `photo_id` from the photo URL `dep_img9/<photo_id>.jpg` + full name and date of birth | 452 / 471 deputies, **0 conflicts** (438 by both methods, 8 by full name and date only, 6 by photo only) |
| a `#regular` utterance | a "speech" event in the chronology → `id_question` | date + time (±180 s) + «Прізвище І.Б.» (surname and initials) | **98.7 %** directly, 100 % after filling the gaps; median time difference 0 s, p90 13 s |
| a `#chair` utterance | `id_question` | filled in from neighbouring utterances | 19.4 % directly, 99.9 % after filling |
| «За-NNN» in the transcript | a vote event `id_event` | date + number of "for" votes + time (±300 s) | 78.9 % unambiguous, 19.1 % ambiguous (resolved by monotonic alignment by order), 2.0 % unmatched |
| reporter / co-reporter | `reporter_question` | full name within `id_question` | exact name match (speech type D / S comes for free) |
| a ParlaMint sitting | a plenary day | date + transcript URL in `sourceDesc` | 351 / 351 |

**What this gives for 5599** (an end-to-end run, no LLM):
- first reading on 2021-07-01: 8 speakers, including the co-reporter from the committee. The alternatives 5599-1/-2/-3 are separate questions with their own reporters. Votes: inclusion in the agenda (264 "for"), shortened procedure (256), the bill (275), shortening the period before the second reading (216);
- second reading on 2021-09-23: 15 speakers, 2 procedural motions, a vote on removing the chair, 13 votes on amendments, the final vote (279 "for" / 54 "against");
- 2021-10-19: 12 separate resolutions cancelling the decision (5599-П, 5599-П1 … 5599-П11), each with its own author and vote (67–86 "for").

**Vote taxonomy** (16,357 events in the common period, by event name):
- «проект закону …» ("draft law …"): the stage is **not visible** from the name; it is taken from the chair's phrase before «За-NNN» or from `bills_passings`;
- shortened procedure — 1,326;
- inclusion in the agenda — 605;
- shortening the period before the second reading — 373;
- resolutions cancelling the decision — 191;
- repeat first reading — 131;
- return for revision — 87;
- indicative vote — 80;
- amendments — hundreds of events.

**Volume for the LLM** in the common period: 20,601 "question × speaker" pairs (16,158 of them on bills), median 159 words, p90 379, 4.6 million words in total.

### 6.3 NLP tasks

| Task | Task class | Realistic approach | Metric | Gold set |
|---|---|---|---|---|
| Split a sitting into debates on bills | text segmentation + linking to a register | a join with the Rada chronology (time + speaker); rules only for the remainder | accuracy of assigning utterances, boundary F1 | 300 utterances checked by hand |
| Speech type (report, co-report, on behalf of a faction, amendment, explaining the vote, procedure) | classification | rules (role, the chair's phrases) + an LLM for the rest | macro-F1 | a sample of utterances |
| Linking speakers to deputies | entity linking | exact keys | coverage, accuracy | manual check of the remainder |
| Stance of a speech towards a bill | target-dependent stance detection | an LLM with structured output; baselines: zero-shot NLI, a classifier on embeddings | accuracy, macro-F1, inter-annotator κ | manual labelling |
| Arguments with quotes | argument mining, claim extraction | an LLM with extractive quotes, checked by code | shares of exact / snapped / rejected; manual assessment | — |
| Grouping arguments "for" and "against" | clustering | embeddings + agglomerative clustering | manual assessment | — |
| Summary of the debate | grounded summarisation | an LLM on verified arguments only | faithfulness: each sentence ↔ an argument | — |
| Open questions | hybrid retrieval + agent | BM25 on lemmas + dense (bge-m3) + RRF, filters by bill, date, faction | recall@k, nDCG | a set of queries |

**Language features to take into account:**
- Ukrainian morphology;
- the spelling «проект» / «проєкт» (both are used for "draft, bill");
- apostrophes `'` `’` `ʼ`, quotation marks `«»` `""` `„“`;
- 1.5 % of paragraphs in Russian (code-switching);
- transcription noise: «За-25», «Рішення прийнято.», «Дякую.» ("Thank you.");
- irony («комедія під пафосною назвою деолігархізація», "a comedy under the grandiose name of deoligarchisation").

### 6.4 Map of the v1 implementation: what to do with it

| Module | Responsibility | Verdict |
|---|---|---|
| `infrastructure/etl/parser.py` | Parsing TEI transcripts | **Rewrite**: keep the language, time, order, reactions, `note`, the exact text; streaming parsing |
| `infrastructure/etl/speaker_parser.py`, `org_parser.py` | Reference lists of persons and organisations | **Keep the logic, extend it**: organisation types, relations, affiliation roles |
| `repository.py` → `get_speaker_with_faction` | Faction on a date | **Rewrite**: filter `parliamentaryGroup` + `member` |
| `repository.py` → `search_speaker_by_name_fragment` | Fuzzy speaker search | **Delete** |
| `repository.py` → `search_diverse`, `search_by_keyword` | Retrieval | **Replace** with hybrid retrieval (only for the open-question mode) |
| `application/services/embedding_service.py`, `use_cases/etl/reindex_all.py` | Embedding | **Keep the idea** (batches, falling back to single requests on failure, `is_failed`); drop the E5 prefixes |
| `tools/enriched_search_tool.py` (HyDE) | Retrieval | **Remove from the main pipeline**; HyDE as an experiment in the open mode |
| `preprocessing.py` | Guessing the context | **Delete**: the context is given by the structure of the data |
| `tools/evidence_verification_tool.py` | Quote verification | **Keep the tests as a specification, rewrite the algorithm**: normalisation, authorship check, offsets, `exact` / `snapped` / `rejected` |
| `crew.py`, `config/*.yaml`, `askaboutrada/main.py`, `knowledge/` | CrewAI orchestration | **Delete** |
| `domain/models.py` | Answer schema | **Replace** with a new schema with source references |
| `presentation/api`, `presentation/bot` | Interfaces | **Rewrite**: asynchronous, precomputed results from a cache, escaping |
| `migrations/init.sql` | Database schema | **Rewrite** for the new data model |
| `results/deoligarchization/` | 9 runs | **Kept** in [`docs/v1-runs/`](../../v1-runs/) as the "before" artefact |

---

## 7. Checking the v2 plan's assumptions against the data

| v2 assumption | Verdict | Grounds |
|---|---|---|
| «Невідомий спікер» ("Unknown speaker") means a complex linking stage is needed | False | Within ParlaMint, linking is exact (93,632 / 93,633); «Невідомий спікер» is an artefact of the LLM. The person ↔ `rada_id` link comes from the photo and the full name with date of birth: 452 / 471, 0 conflicts |
| Splitting "first by the TEI structural markup" | False | One `debateSection` per file |
| Fallback: the announcement «переходимо до розгляду законопроєкту № …» ("we move on to consideration of bill No. …") | Covers ~1/3, and **is not needed** | 32 % of announcements have a number. The Rada chronology gives the question for 98.7 % of deputies' utterances directly |
| "A block lasts until the next announcement" | Incomplete | Siumar talks about 5599 before the announcement, and the Rada assigns her speech to the previous question. Mentions of a bill outside its question are a separate, secondary layer |
| Roll-call votes are available | Yes, and with the faction at the moment of the vote | `result_by_name[{id_mp, faction, result}]` in the chronology |
| The unit is a single bill | Incomplete | Alternative bills (`N-1`…), revised ones (`N-д`) and cancelling resolutions (`N-П…`) are separate questions; a "bill family" is needed |
| Vote types: as a basis / as a whole / procedural | Not enough | Amendments, cancelling resolutions (5599-П1…П3) and polarity relative to the bill are needed |
| Discrepancy: stance `pro` with a «Проти» ("Against") vote | Polarity and the target of the vote are needed | "For" a cancelling resolution = against the law; a vote for an amendment is not a vote for the bill |
| One stance per speaker across all readings | Risky | The stance can change between readings and versions; alternative bills (5599-1, Buimister's antitrust bill) |
| Timestamps and «За-NNN» tallies | Not used in the plan | 66,216 timestamps and 23,303 tallies give a deterministic anchor for stitching the transcript to the votes |
