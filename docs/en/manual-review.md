**English** · [Українська](../uk/manual-review.md)

# Manual review of speech analysis

This folder holds CSVs in which a person judges what the model read out of speeches. One of the M3 gates is a review of the 5599 family with no gross errors ([M3 design](plans/m3-speech-analysis.md), §14).

The file is written by the command:

```bash
dotnet run --project src/Rada.Pipeline -- export-review                 # 5599, the pages' configuration (Analysis:Pages)
dotnet run --project src/Rada.Pipeline -- export-review --bills 5599 2178 --temperature 0
dotnet run --project src/Rada.Pipeline -- export-review --bills 3450 --blind  # without the model's conclusion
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
| `correct_label` | The speaker's stance: `pro`, `con`, `conditional`, `neutral` or `unclear`. If the model's label is correct, copy it. `conditional` only when the speaker says they will support (vote for) under a condition; "for the idea of the law, but against this text" is `con`. |
| `correct_target` | What the speech is about: `bill` (the subject under consideration), `procedure` (how to consider it, not what) or `other_bill` (another bill or topic). The line between `bill` and `procedure` is described below, in "Procedure or substance". |
| `arg1_faithful` … `arg3_faithful` | `yes`: the quote supports the claim. `partly`: the claim is broader than the quote or retells it inaccurately. `no`: the quote does not support the claim. If there is no argument, leave it empty. |
| `gross_error` | `yes` if this must not be shown on the site: the stance reversed (`pro` ↔ `con`), the speaker credited with something they did not say, sarcasm retold as a real demand. Otherwise `no`. How this applies to arguments is described in "Gross errors and argument polarity". |
| `note` | First the tags from "Tags in `note`", separated by spaces, then briefly what is wrong. |

What the stance is towards:
- in a speech about an amendment, towards the amendment;
- in a debate on cancelling a decision (`CANCEL`), towards the law itself, not the resolution. So «не скасовувати» ("do not cancel") means `pro`, and a report by the author of a cancel resolution is a call to reject the law, that is `bill` and `con`;
- otherwise, towards the bill at this stage.

If the speech is not about the subject under consideration (`target` is `procedure` or `other_bill`), the stance counts as `unclear` whatever the model's label. The code counts it the same way.

## Procedure or substance

`target = bill` if the speech has a sentence that can be given as a verbatim quote and that:
- directly judges the content of the law, or
- calls for voting for or against the law, adopting it, rejecting it or sending it back for revision.

If there is no such sentence, only the order of consideration, the Rules of Procedure, amendments as procedure, the chair's actions or requests that do not say how to vote («поставте на голосування», «оголосіть перерву», «дайте слово»), it is `procedure`. A single passing word does not make a speech `bill`: it takes a sentence that judges or calls.

A report or co-report on behalf of a committee passes on the committee's recommendation, not necessarily the speaker's own view. The recommendation is judged as a call: «рекомендує… прийняти за основу» means `bill` and `pro`, «рекомендує… відхилити» means `bill` and `con`. A recommendation with no direction («визначитися шляхом голосування») is not a call. All such reports are judged this way. A committee representative's speech on an amendment the committee proposed («поправка, яку запропонував Комітет», «у редакції, запропонованій Комітетом») is a recommendation to adopt it: `bill` and `pro` towards the amendment.

Examples from 5599:
- «в цьому законі є одна можливість перебрати медіаактиви», «поданий закон суперечить восьми статтям Конституції України» judge the content: `bill`;
- «порушення права законодавчої ініціативи ставить під сумнів конституційність ухвалення рішень» is about the way of consideration: `procedure`;
- a report proposing to shorten the deadline and consider the law «структурними частинами» is `procedure`;
- a committee co-report «рекомендувати… прийняти його за основу» calls for adoption: `bill`, `pro`;
- in `CANCEL` debates, the argument «закон ухвалено з порушенням Регламенту» is about the way the law was adopted, that is procedure (the `polarity` tag), while «закон про узурпацію, який порушує Регламент» mixes content and procedure and is not tagged.

This rule is stricter than prompt v2, where `procedure` is a speech "mostly" about how to consider. So a difference of definition is tagged apart from a reading error (the `def:procedure` tag below).

## Gross errors and argument polarity

A gross error is judged by what the site shows: the stance, the text of the claim with its quote, and the rationale (`rationale`) that the speech page shows. For the stance and the rationale:
- a wrong label on a speech that is really `procedure` is a gross error only if the text of the speech points the opposite way (for example, the model says `con` while the speaker defends the law's consideration against blocking). If the label goes the speech's way, it is not a gross error;
- a rationale that reverses the stance (`pro` ↔ `con`, including when it says the speaker "supports the cancellation" while they are against the resolution) is a gross error, even when the label is right. An inexact rationale in the same direction is not.

Argument polarity is not shown on the site, so:
- if the text of the claim is true and only the polarity is wrong, it is a `flip:argN` or `polarity:argN` tag in `note`, not a gross error;
- if the text of the claim presents sarcasm or irony as the speaker's real view, it is a gross error, whatever the polarity and even when the stance is right;
- if the claim changes what the speaker thinks or asserts, it is a gross error ("the speaker credited with something they did not say"). An inexact retelling in the same direction (an added word, a detail from the bill's title, a broader wording) is `partly` or `no` in `argN_faithful`, not a gross error.

## Dev set and the number for the report

The 54 speeches of 5599 are a dev set. The rules of this review were worked out on them, and prompts v1 and v2 were tuned on them too: the quick test of the drafts is 30 of these 54 speeches, and the sample that measured v1 → v2 held every substantive speech of 5599 ([M3 design](plans/m3-speech-analysis.md), §1). So the number from this review is optimistic already for v2, and even more so for v3, which will fix the defects found here.

The number for the README and for comparing prompt versions is measured on speeches seen neither while tuning the prompt nor while working out the rules: another bill outside the measurement samples, or G2. During such a review the rules of this document are frozen, and stance and `target` are labelled first, without the model's conclusion in sight.

So a held-out review has two passes:
1. `export-review --blind` writes the same speeches without the model's columns and without `site_path` (the demo profile shows the model's conclusion on the speech page), to `<families>-<configuration>-blind.csv`. A person fills in `correct_label`, `correct_target` and `note`.
2. Then the ordinary file is exported, the blind labels are copied into it unchanged, and the person judges the arguments (`argN_faithful`) and `gross_error` with the model's conclusion in sight.

The held-out sample of prompt v2 is family 3450 (49 speeches; MVP plan, S3b): it has no speeches from the quick test or the measurement samples.

## Tags in `note`

Tags go at the start of `note`, separated by spaces, so that they can be counted:
- `def:procedure`: the model put `procedure` as the prompt says, because the speech is mostly procedural, but under "Procedure or substance" it is `bill`. A difference of definition, not a model error, which the next prompt version will fix;
- `polarity:argN`: argument N is about procedure (order of consideration, Rules of Procedure, amendments, the chair) but has polarity `pro` or `con`. The prompt says to return an empty list of arguments for procedure. Polarity is not shown on the site, so on its own this is not a gross error. But the MCP server returns polarity and filters by it, so the share of such arguments is counted separately;
- `flip:argN`: argument N is on substance but its polarity is reversed: `pro` when the claim speaks against the subject under consideration, or `con` when it speaks for it. Most often the model confused the subject (an alternative bill) or missed sarcasm. `neutral` instead of `pro` or `con` is not tagged;
- `def:cancel`: in `CANCEL` debates the model's label describes the stance towards the resolution, not the law. The model was given the resolution as the subject and the prompt does not say the stance is towards the law, so this is a defect in how the task is set. If it reverses the stance on the site, the gross error stays.

`polarity` and `flip` are counted apart because their causes differ: `polarity` means the model broke the prompt's rule "procedure → empty list", which code can partly fix, while `flip` is a reading error that the prompt or the model has to fix.

Judge by the text of the speech, not by how the person voted or what is known about them. This review is not the gold set for the M4 metrics: it checks one configuration, while the G2 gold set is labelled separately, without the model's conclusions in sight.
