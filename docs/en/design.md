**English** · [Українська](../uk/design.md)

# Design: what it is and why

> What AskAboutRada shows, what the first prototype taught, the principles everything else follows, and the limits of what it can claim. This is the target system; what is built so far is in the [roadmap](roadmap.md). It replaces the [v2 plan](history/v2-plan.md): it keeps its principles and corrects the assumptions that the data did not confirm. The audit of the v1 prototype and the domain knowledge map: [analysis/v1_audit_and_knowledge_map.md](analysis/v1_audit_and_knowledge_map.md). The scripts that measured the numbers here: [research/spikes/](../../research/spikes/) ([guide](research-spikes.md)); data snapshot: 2026-10-24.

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

## 2. What we learned and why it is built this way

### Lessons of v1

The full audit is in [docs/en/analysis/v1_audit_and_knowledge_map.md](analysis/v1_audit_and_knowledge_map.md). In short:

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

AskAboutRada is built as a **pipeline that joins official data**, not as a retrieval system. Without a single LLM call, the prototype reconstructed the whole history of 5599:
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

## 4. Limitations and responsible use

- **Stance in a speech is not the same as a vote.** A deputy may criticise a bill and still vote for it because of amendments, a compromise or party discipline. A discrepancy is a fact to check, not an accusation.
- **The model can be wrong.** Stance in a speech is the model's conclusion. So every conclusion comes with a quote and the share of runs that agree, and quality is published in the evaluation reports.
- **The system does not attribute motives.** It shows only what was said and how the vote was cast.
- **Errors in the data are possible**, both in the transcripts and in the alignment. Unlinked speakers get neither a faction nor votes. Utterances assigned automatically are marked as such.
- **The same rules for everyone.** No settings or prompts that concern particular factions or persons. The model does not see who is speaking.
- **An error about a specific deputy takes priority.** Report a wrong quote, faction or vote through an issue labelled `data-error`, with a reference to the `segment_id` or `vote_event_id`.
