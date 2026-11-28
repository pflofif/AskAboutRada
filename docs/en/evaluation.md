**English** · [Українська](../uk/evaluation.md)

# Quality evaluation

> How quality is measured: gold sets, metrics, baselines and experiments. The manual gold sets: [gold-sets.md](gold-sets.md); the manual review of the model's analysis: [manual-review.md](manual-review.md); the evaluation reports: [eval/reports/en/](../../eval/reports/en/).

`Rada.Eval` *(planned, M4)* is a Python module (uv) in `eval/`. It will read the database, compute the metrics, run the baselines and experiments, and generate a committed report in `eval/reports/`. Until then, `analysis-report` writes the report of each analysis configuration there, and a person reviews the model's reading of bill 5599.

## 1. Gold sets

| Set | What it contains | Size | How it is made |
|---|---|---|---|
| G1 `alignment.csv` | utterance → the correct agenda question | 300 utterances: stratified by year, role, method `direct` / `fill` | by hand, from the transcript and the chronology |
| G2 `stance.csv` | speech → stance, target, note | ≥ 300 speeches: stratified by faction (both coalition and opposition), stage, speech type; includes `ru` speeches | two annotators on 30 % → Cohen's κ; guide `eval/gold/GUIDE.md` |
| G2b `speech_type.csv` | speech → speech type | 200 | by hand |
| G3 `quotes/` | synthetic distortions and fabricated quotes | generated | code |
| G4 `vote_kinds.csv` | vote → kind and polarity | 200 | by hand |
| G5 `questions.yaml` | open question → expected bills, persons, citations | 40 | by hand |

**Stance is labelled in the speech itself**, not from the vote. The annotator guide has examples of the boundaries between `conditional`, `neutral` and `unclear`.

## 2. Metrics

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

## 3. Baselines and experiments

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
