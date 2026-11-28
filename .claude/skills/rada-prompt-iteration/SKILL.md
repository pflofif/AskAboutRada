---
name: rada-prompt-iteration
description: Change the AskAboutRada speech-analysis prompt the measured way - one edit per new spike draft, measured with compare.py on the 30-speech quick test and on the full sample, accepted only by the rule, then promoted to a new prompt version in Rada.Analysis with its tests, docs and a new evaluation report. Use when the model's analysis shows a defect (rejected quotes, flipped stance, procedure not recognised, sarcasm read literally, invented claims), when the user proposes a prompt change, or when shipping a new prompt version.
---

# Prompt iteration

## Ground rules

- The model only reads speeches: arguments with verbatim quotes, and a stance. Facts (votes, factions, dates,
  stages) come from data, never from the model.
- Neutral: the same prompt for everyone. No rules or examples aimed at a faction or a person. The model never sees
  who speaks (`SpeakerMask`).
- Never edit the model's answers by hand. Change the prompt or the code, then run again.
- Claude's reading (`research/spikes/m3_quick_test/claude_reading.tsv`) is a debugging aid, not gold. Gold is
  labelled by a person (`eval/gold/`, `eval/review/`).
- Existing drafts in `research/spikes/m3_local_llm.py` are frozen: their hashes are cited in
  `docs/en/plans/m3-speech-analysis.md`. Always add a new draft.
- One edit per draft, measured before the next.
- A shipped prompt change comes with a new report in `eval/reports/` (AGENTS.md).

## 1. Export a fresh sample

The sample depends on the state of the database: `debates` changes the `speech_id` of amendment speeches.
Export it now and keep it next to the runs:

```bash
D=data/spikes/m3-$(date +%F); mkdir -p $D
. .claude/skills/rada-db/scripts/rada-env.sh && q -At < research/spikes/m3_sample.sql > $D/sample.json
```

## 2. Add the draft

In `m3_local_llm.py`, add the wording of the edit to `EDITS` under a new key, and a new entry in `DRAFTS` made of
the edits of the best accepted draft plus that one key. Prompt v2 is `draft8` = `["claim_free", "procedure",
"irony"]`, so the next draft is `draft9` = those plus the new edit. Update the `--prompt` help if needed.

## 3. Measure on the quick test

Run the baseline and the new draft on the 30 speeches of 5599, each about 15 minutes; start them in the
background as rada-long-run describes:

```bash
python -I -X utf8 research/spikes/m3_local_llm.py $D/sample.json $D/draft8.jsonl --prompt draft8 --ids research/spikes/m3_quick_test/ids30.txt
python -I -X utf8 research/spikes/m3_local_llm.py $D/sample.json $D/draft9.jsonl --prompt draft9 --ids research/spikes/m3_quick_test/ids30.txt
```

Compare the runs, baseline first (any number of run files; a file with several runs per speech counts by
majority):

```bash
python -I -X utf8 research/spikes/m3_quick_test/compare.py research/spikes/m3_quick_test/ids30.txt research/spikes/m3_quick_test/claude_reading.tsv $D/draft8.jsonl $D/draft9.jsonl $D/sample.json
```

## 4. Accept or reject

Accept an edit only if all of these hold:
- agreement of labels (pro / con / other) does not drop;
- pro ↔ con errors do not grow;
- the defect the edit targets is fixed.

A difference of 1-2 speeches is the noise of one run. If the result is doubtful, run both drafts 3 times at
T = 0.7, but only on the speeches where the drafts differ or that the edit targets (`--ids <subset> --runs 3
--temperature 0.7`); that is about ten times cheaper than all 30.

Then run the accepted draft on the whole sample (about 94 speeches). It must keep valid output ≥ 99 % and
rejected quotes ≤ 5 %, and must not be worse than the baseline on the same sample. The spike prints a summary at
the end of its log.

Record the numbers of every edit, rejected ones included, in section 1 of the design and in
`docs/en/research-spikes.md`, each in both languages (`docs/en/` and `docs/uk/`).

## 5. Promote to a prompt version

1. Add `src/Rada.Analysis/Prompts/speech-analysis.vN.md` (front matter `version: N.0.0`, then the system text)
   and `speech-analysis.vN.schema.json`. Write both from the spike's `SYSTEM` and `SCHEMA` with a short script
   (import the spike, `select_prompt("draftK")`, write the files) rather than retyping, so the hash matches.
2. In `PromptCatalog` (`src/Rada.Analysis/SpeechPrompt.cs`), add a `SpeechAnalysisVN` property, add it to `All`
   (stored runs of older prompts still need theirs) and point `Current` at it.
3. Tests: in `tests/Rada.Analysis.Tests/PromptCatalogTests.cs`, a test that `SpikeHash` of the new version equals
   the draft's hash from the spike log and the version is `N.0.0`; update tests that pin the version string (for
   example `QualityReportStageTests`). Build and run the tests (rada-verify).
4. Docs, in English and Ukrainian: design §5 (text and hash) and §1 (numbers), `docs/en/roadmap.md` (M3),
   `docs/en/progress.md`. The prompt text itself is data: quote it in Ukrainian in both versions of the design; the
   English one may add a translation, marked as such.

## 6. Run and report

1. Run `analyze` on the set with the new prompt (rada-long-run).
2. Run `analysis-report`, which writes the new report to `eval/reports/` in English and Ukrainian (`en/` and
   `uk/`), and `export-review` for the user's manual review.
3. Commit the code and tests as one commit ("add prompt vN: ..."), and the report and docs as another
   ("record ...").
