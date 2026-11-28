**English** · [Українська](../uk/algorithms.md)

# Algorithms

> The deterministic algorithms of the pipeline and the one place where a language model reads. §9–§11 are planned (M5, M6).

Each algorithm has an acceptance criterion. The target values are starting points; the first evaluation report calibrates them.

## 1. Person linking

1. Take `photo_id` from the ParlaMint photo URL (`static.rada.gov.ua/dep_img9/<photo_id>.jpg`) and find the deputy with the same `photo_id` in `mps09-data`.
2. Independently, find the deputy by normalised full name and date of birth.
3. If both methods give a result and the results differ, that is a conflict: no link is created, and the record goes to `data/review/unresolved_speakers.csv`.
4. If at least one method gives a result, create a link that records the method.
5. Guests and government members who are not deputies are full persons without a `rada_id`: they have speeches but no votes.

**Acceptance:** 0 conflicts; every deputy of the 9th convocation who spoke in the overlap period has a link or a row in the report for review. Prototype: 452 / 471, 0 conflicts.

## 2. Aligning the transcript with the chronology

1. **Utterance start time** is the last `<time when>` before the utterance. Record whether the timestamp stands immediately before it.
2. **Candidates** are «виступ» ("speech") events of the same day within ±180 s with the same "surname + initials" key (apostrophes and case normalised).
3. **Choice:** the nearest candidate under a **monotonicity constraint**: matches may not cross in time. This is dynamic programming over two sequences of one day.
4. **The utterance gets the event's `question_id`** with the method `direct`. The rest, mostly the chair, are filled from the nearest matched utterance with the method `fill`. If the neighbouring `direct` utterances have different questions, a `fill` utterance moves to the next question only when it contains an announcement of moving on to it.
5. **Mentions outside the debate:** paragraphs of other questions that contain the bill number or its normalised title are marked as `mention`.

**Acceptance:** accuracy of assigning deputies' utterances ≥ 98 % on gold set G1. Errors at question boundaries are reported separately. Prototype: 98.7 % matched directly, without the monotonicity constraint. Implementation (M1): 98.3 % matched directly, with the constraint; the rest are `fill`.

## 3. Vote anchors in the text

The chair's «За-NNN» ("For: NNN") paragraphs are aligned with the votes of the same day. Each pair (time, number of "for" votes) must match, and the order must be monotonic. Ambiguous cases (19 %), such as amendment marathons with identical totals, are resolved by order.

The result is `vote_events.anchor_segment_id`, the vote's place in the transcript. It gives three things:
- **the stage of the vote**, from the chair's phrase before the anchor («за основу», «в цілому», «за основу та в цілому», «повторне друге читання»: "as a basis", "as a whole", "as a basis and as a whole", "repeat second reading");
- **linking speeches to amendments** in the second reading: a speech between the announcement «правка N, Прізвище» ("amendment N, Surname") and the anchor of the vote on amendment N;
- **exact boundaries** inside long questions.

**Acceptance:** ≥ 97 % of the totals have an unambiguous pair after alignment. Implementation (M1): 97.3 % (16,192 of 16,647 in the overlap period).

## 4. Bill family and stages

- **`family_key`** is the base number. The role of each family member is determined from `bills_main` (type, title) and the suffix: main, alternative (`-1`, `-2`…), revised (`-д`), resolution (`-П`, `-П1`…).
- **Numbers such as `2178-10`**, where an alternative bill became the main one, are classified by the `bills_main` data, not by the suffix alone.
- **Manual corrections** live in `data/overrides/families.csv`.

**Debate stage:** `R1` (first reading), `R1W` (as a basis and as a whole), `R2` (second reading), `RR` (repeat reading), `CANCEL` (resolution cancelling the decision), `FIX` (removing inconsistencies, technical and legal amendments), `VETO` (the President's proposals). It is determined from the stages of the question's votes (§3, §5) and from `bill_passings`.

## 5. Vote semantics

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

## 6. Speeches and speech types

**A speech** is all utterances of one person within one question, in transcript order, with paragraph identifiers. Its type is determined by rules, from the more specific to the more general:

| Type | Rule |
|---|---|
| `chair` | the utterance's role is `#chair`; not analysed |
| `report` / `co_report` | the person is in `question_reporters` with type D / S (through the bill family) |
| `amendment` | second reading, and the speech is linked to amendment N (§3) |
| `vote_motive` | the chair before it says «з мотивів голосування» ("on the motives for the vote", i.e. explanation of vote) |
| `faction_statement` | the chair gives the floor «від фракції / групи» ("on behalf of the faction / group") |
| `question` | the block of questions to the reporter |
| `discussion` | everything else |
| `procedural` | a short speech (< 25 words) without substantive markers; not analysed |

**Acceptance:** macro-F1 ≥ 0.85 on gold set G2b.

## 7. Speech analysis (LLM)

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

**Models** are connected through `IChatClient` from Microsoft.Extensions.AI. Decision of 2026-10-31: **only local models through Ollama** (`qwen3:8b`; other local models for comparison in E1), at no cost. There is no cloud provider, but the abstraction allows one to be connected later. The measurement and the plan are in [docs/en/plans/m3-speech-analysis.md](plans/m3-speech-analysis.md).

## 8. Quote verification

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

## 9. "Said ↔ voted" discrepancies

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

## 10. Argument map and summary

1. **Embedding:** arguments (`claim`) with verified quotes are embedded with `bge-m3`.
2. **Clustering:** separately for each polarity within a bill family, agglomerative, by cosine distance; the threshold is tuned in experiment E6.
3. **Cluster names:** the LLM gives each cluster a neutral name based only on its arguments. A cluster stores the IDs of all its arguments and speakers.
4. **Debate summary:** built only from the cluster names, the number of arguments in each cluster and the vote results. Every sentence refers to cluster IDs, and code checks that the references exist.

## 11. Open-question mode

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

**References:** an answer must refer to a `segment_id` or a `vote_event_id`. Code checks that they exist, and quotes must pass §8. If they do not, the answer is shown with a warning.
