**English** · [Українська](../uk/test-fixtures.md)

# Test fixtures

Two real plenary days around bill No. 5599 («про олігархів», "on oligarchs") from both sources. The layout is the same as in `data/`, so the whole pipeline can run on the fixtures: `--data tests/fixtures`.

| Day | What happened | ParlaMint | Rada chronology |
|---|---|---|---|
| 2021-07-01 | First reading of 5599 together with the alternatives 5599-1/-2/-3 | `-m0`, `-m1` | `01072021.json` |
| 2021-09-23 | Second reading: amendments and the vote as a whole | `-m0`, `-m1` | `23092021.json` |

## What is trimmed

- **`ParlaMint-UA-listPerson.xml`, `ParlaMint-UA-listOrg.xml`** — only the persons who spoke on these two days, and the organisations their affiliations refer to.
- **Chronology** — all questions and events unchanged, but roll-call records are kept for four votes only:
  - 14271 — inclusion in the agenda;
  - 14273 — as a basis;
  - 15527 — amendment No. 10;
  - 15540 — as a whole.

  Other votes keep only their totals.
- **Agenda, bills, passage stages** — the questions of these days and the whole 5599 family.
- **`mps09-data.json`, `mps.json`, `factions.json`, `mps-trans_fr.csv`** (faction membership with exact times) — full copies.
- **`manifest.json`** is written by hand with `fixtures-*` versions: the ingest stages need a manifest, and `fetch` does not run on the fixtures.

Rebuild from `data/`:

```bash
python -I -X utf8 tests/fixtures/make_fixtures.py data tests/fixtures
```

## Attribution

- Transcripts and the registries of persons and organisations: the [ParlaMint-UA 4.0.1](http://hdl.handle.net/11356/1900) corpus, CLARIN.SI, CC BY 4.0.
- Chronology, agenda, deputies, bills: [the open data portal of the Verkhovna Rada of Ukraine](https://data.rada.gov.ua/open/data).
