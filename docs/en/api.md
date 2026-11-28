**English** · [Українська](../uk/api.md)

# API and page format

> The JSON of the pages that `materialize` stores and the read-only API serves as they are, and the API's endpoints.

## 1. The page format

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

---

## 2. What is implemented

Pages are built by the `materialize` stage (the contract is the record types in `src/Rada.Core/Pages/`, JSON in snake_case). Of the LLM fields, a speech's `analysis` (`stance` and `arguments`) came with M3; `discrepancy`, `argument_map`, `summary` and `mentions` are planned (roadmap M5). The implementation differs from the example above as follows:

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

---

## 3. Endpoints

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
| `POST` | `/api/ask` | Open-question mode (algorithms §11), planned for M6 |
