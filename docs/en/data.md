**English** · [Українська](../uk/data.md)

# Data

> The two sources, how they are stitched together, and the quirks of the data that the code has to handle. The current numbers on the full data are in the [data-quality report](reports/data-quality.md).

## 1. Sources

| Source | What we take | Format | Coverage |
|---|---|---|---|
| [ParlaMint-UA 4.0.1](http://hdl.handle.net/11356/1900) (CLARIN.SI, CC BY 4.0) | Transcripts: utterances, paragraphs, paragraph language, timestamps, stage directions from the hall; registries of persons (full name, birth, photo, affiliations) and organisations (types, coalition and opposition over time) | TEI XML | Full corpus: 2002–2023. Locally: 433 sittings, 2019-01-15 … 2023-11-10 |
| [Rada open data](https://data.rada.gov.ua/open/data) | The chronology of consideration (speeches and votes with times, roll-call results), agenda questions with numbers and reporters, deputies of the 9th convocation, moves between factions with exact times ([`mps-trans`](https://data.rada.gov.ua/open/data/mps-trans)), bills and their passing stages | JSON / CSV / TSV | 9th convocation, 2019-08-29 → today, updated hourly; the bill registry only up to 2025-01-03 |

**Overlap period: 2019-08-29 … 2023-11-10.** That is 351 sittings, and every day has a chronology. For these years the system shows both speeches and votes. After 2023-11, votes only, until the Rada's own transcripts are added (milestone M7).

## 2. How the sources are stitched together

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

Measured in [`research/spikes/alignment.py`](../../research/spikes/alignment.py):

| Link | Result |
|---|---|
| ParlaMint person ↔ deputy | 452 of 471: 438 by both methods, 8 by name and date only, 6 by photo only; 0 conflicts |
| Deputy's utterance ↔ agenda question | 98.7 % directly, 100 % after filling gaps; time difference: median 0 s, p90 13 s |
| Chair's utterance ↔ question | 19.4 % directly, 99.9 % after filling gaps |
| «За-NNN» ↔ vote | 78.9 % unambiguous, 19.1 % ambiguous, 2.0 % unmatched |

## 3. Data quirks to account for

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

## 4. Snapshots and reproducibility

The `fetch` command downloads the Rada data and writes `data/manifest.json`: the URL, time, size, SHA-256, ETag and Last-Modified of each file, plus a fingerprint of the local ParlaMint copy (edition, number of files, SHA-256 of each). The portal supports conditional requests, so a repeated `fetch` downloads nothing if the data has not changed. Every build refers to the snapshot versions, so an answer can always be reproduced on the same data.
