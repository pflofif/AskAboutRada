**English** · [Українська](README.uk.md)

# Manual review of speech analysis

This folder holds CSVs in which a person judges what the model read out of speeches. One of the M3 gates is a review of the 5599 family with no gross errors ([M3 design](../../docs/plans/m3-speech-analysis.md), §14).

The file is written by the command:

```bash
dotnet run --project src/Rada.Pipeline -- export-review                 # 5599, the pages' configuration (Analysis:Pages)
dotnet run --project src/Rada.Pipeline -- export-review --bills 5599 2178 --temperature 0
```

The file name is made of the families, the prompt, the model and the temperature: `5599-speech-analysis-v2-qwen3-8b-t0.7.csv`. The command does not overwrite an existing file, because it may already contain judgements. To get a fresh one, rename the old one.

One row is one speech that the model read. Do not change the columns that come from the database:
- the speech: `speech_id`, date, speaker, bill number, stage, type, amendment, words, the full text (`text`), the path on the site (`site_path`) and the official transcript (`source_url`);
- the model's conclusion: `label`, `target`, `agreement` (how many runs agree with the label), `rationale`;
- up to three arguments of the representative run, the same one the page shows: `argN_polarity`, `argN_claim`, `argN_quote` and `argN_check`. The last column shows the result of quote verification: `exact`, `snapped` or `rejected: <причина>` (with the reason). Rejected quotes are not visible on the site.

If a row has `label = invalid`, the model gave no valid answer in any run.

## What to fill in

| Column | Value |
|---|---|
| `correct_label` | The speaker's stance: `pro`, `con`, `conditional`, `neutral` or `unclear`. If the model's label is correct, copy it. |
| `correct_target` | What the speech is about: `bill` (the subject under consideration), `procedure` (how to consider it, not what) or `other_bill` (another bill or topic). |
| `arg1_faithful` … `arg3_faithful` | `yes`: the quote supports the claim. `partly`: the claim is broader than the quote or retells it inaccurately. `no`: the quote does not support the claim. If there is no argument, leave it empty. |
| `gross_error` | `yes` if this must not be shown on the site: the stance reversed (`pro` ↔ `con`), the speaker credited with something they did not say, sarcasm retold as a real demand. Otherwise `no`. |
| `note` | Briefly, what is wrong. |

What the stance is towards:
- in a speech about an amendment, towards the amendment;
- in a debate on cancelling a decision (`CANCEL`), towards the law itself, not the resolution. So «не скасовувати» ("do not cancel") means `pro`;
- otherwise, towards the bill at this stage.

If the speech is not about the subject under consideration (`target` is `procedure` or `other_bill`), the stance counts as `unclear` whatever the model's label. The code counts it the same way.

Judge by the text of the speech, not by how the person voted or what is known about them. This review is not the gold set for the M4 metrics: it checks one configuration, while the G2 gold set is labelled separately, without the model's conclusions in sight.
