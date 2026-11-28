**English** · [Українська](../uk/research-spikes.md)

# Checks on the data (spikes)

One-off scripts that checked assumptions before the current design was made. This is not production code: they only need to reproduce the numbers in the [audit](analysis/v1_audit_and_knowledge_map.md) and the design docs ([design](design.md), [data](data.md)).

## Preparation

```bash
# ParlaMint-UA 4.0.1 (TEI) must be in data/parlamint/
bash research/spikes/download_rada_open_data.sh data/rada   # Rada open data, ~25 MB zipped
```

The scripts read downloaded data, so they run in isolated mode: `python -I -X utf8 ...`. Only `lxml` is needed.

For `m3_local_llm.py`, the sample comes from `m3_sample.sql` (`psql -At -f research/spikes/m3_sample.sql > sample.json` on a database after `debates`), and the set of 20 families for M3 from `m3_bills.sql`; Ollama is needed at `localhost:11434`. The script appends results to the file and continues from where it stopped; on Windows it keeps the laptop from falling asleep.

### M3 prompt drafts and the quick test

`--prompt` selects a draft: `draft1` and `draft2` are as they were (their texts and hashes are cited in the [M3 design](plans/m3-speech-analysis.md)); `draft3`…`draft6` are the first draft plus edits from `EDITS` (the `claim` style, procedural speeches, the subject of the stance for cancellations, irony), one at a time. **Prompt v1 = `draft6`** (the first draft + `claim` + procedure + irony); the edits «предмет позиції: закон № N» ("subject of the stance: law No. N", `draft5`) and «суцільна цитата, не підганяй під claim» ("one continuous quote, do not fit it to the claim", `draft7`) were not accepted (section 1 of the design). **Prompt v2 = `draft8`**: v1 whose `claim` edit lacks «лише те, що сказано в абзаці з цитатою» ("only what is said in the paragraph with the quote") (2026-11-16: rejected quotes 5.0 % → 2.1 % on 94 speeches, the same labels).

The quick test is `m3_quick_test/`: 30 speeches of 5599 (`ids30.txt`), Claude's reading (`claude_reading.tsv`, a reference point for debugging, not a gold set) and `compare.py`, which compares any number of runs with the reading (a file with several runs per speech is counted by majority, a tie is `unclear`; it also reports, separately, the results with the code rule "`target ≠ bill` → `unclear`" and the recognition of procedural speeches):

```bash
python -I -X utf8 research/spikes/m3_local_llm.py sample.json draft6.jsonl --prompt draft6 --ids research/spikes/m3_quick_test/ids30.txt
python -I -X utf8 research/spikes/m3_quick_test/compare.py research/spikes/m3_quick_test/ids30.txt research/spikes/m3_quick_test/claude_reading.tsv draft4.jsonl draft6.jsonl sample.json
```

**Export the sample from a database after the amendment linking fix** (commit `22ff0b7`, 2026-10-31): lines 13–17 of the reading describe the new texts of the reporter's speeches, while the speech with the same `speech_id` before the fix talked about a different amendment. After the fix, `m3_sample.sql` gives 94 speeches instead of 92 (5599: 55 instead of 53); 76 match the previous sample by both `speech_id` and text. The numbers for drafts 1–6 in the design were obtained on the sample **before** the fix.

For the product, the Rada data is downloaded by `dotnet run --project src/Rada.Pipeline -- fetch` into the same `data/rada/` layout, with a manifest and conditional requests. The shell script stays so that the checks can be reproduced without .NET.

## Scripts and results (data snapshot 2026-10-24)

| Script | What it checks | Result |
|---|---|---|
| `corpus_stats.py data/parlamint` | Size and composition of the corpus | 433 sittings (2019-01-15 … 2023-11-10), 93,633 utterances, 318,643 paragraphs, 4,872 `ru` paragraphs, 23,303 «За-NNN» ("For: NNN") totals |
| `parlamint_linking.py data/parlamint` | `u@who` → person and faction at a date | 93,632 / 93,633 utterances linked; exactly one faction at the date for 40,317 deputies' utterances; ambiguous: 6 |
| `agenda_announcements.py data/parlamint` | How the chair announces questions | 3,212 announcements: with a number 32 %, with a title only 33 %, neither 35 % |
| `alignment.py data` | Stitching ParlaMint to the Rada data (2019-08-29 … 2023-11-10) | Table below |
| `m3_local_llm.py sample.json out.jsonl` | How a local model (`qwen3:8b` in Ollama) reads speeches with an M3 prompt draft: validity of the structured output, quote verification, labels, time | First draft, 92 speeches: 92 valid, quotes exact 89.1 %, snapped 7.0 %, rejected 3.9 %; 20 s per speech. Prompt v1 (`draft6`): section 1 of the [M3 design](plans/m3-speech-analysis.md) |
| `m3_quick_test/compare.py` | Draft labels against the reading of 30 speeches of 5599 | Section 1 of the M3 design |

### `alignment.py`

| Check | Result |
|---|---|
| ParlaMint person ↔ `rada_id` (photo + full name with date of birth) | 452 of 471 deputies; conflicts between methods: 0 |
| A `#regular` utterance ↔ a «виступ» ("speech") event in the chronology (time + «Прізвище І.Б.», "Surname I.B.") | 98.7 % directly; 100 % get an agenda question after gap filling; median time difference 0 s, p90 13 s |
| A `#chair` utterance ↔ question | 19.4 % directly, 99.9 % after gap filling |
| «За-NNN» ↔ a vote event (same day, ±300 s, the same number of «за» ("for") votes) | 78.9 % unambiguous, 19.1 % ambiguous, 2.0 % unpaired |
| Volume for the LLM | 20,601 "question × speaker" pairs, of which 16,158 on bills; median 159 words, p90 379 |
| Votes in the shared period | 16,357 |

**Caveat.** The "after gap filling" numbers show **coverage**, not accuracy. The boundaries between questions, especially on the chair's utterances, still have to be checked on a manual sample (gold set G1, [evaluation](evaluation.md) §1).
