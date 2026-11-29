**English** · [Українська](../../uk/plans/m3-speech-analysis.md)

# M3 — speech analysis: plan

> The design of M3. Created 2026-10-25, updated 2026-10-31: **local models only, $0** (section 15); in the evening, prompt v1 (sections 1, 5) and masking as implemented (section 4). 2026-11-01: tables, `Rada.Analysis` and commands as implemented (sections 3, 8–10). The order of work, the definition of done and the working practice are in [m3-implementation.md](m3-implementation.md).
> Builds on [algorithms](../algorithms.md) §7–§9, the [evaluation](../evaluation.md), the [roadmap](../roadmap.md) and on a measurement of a local model ([`research/spikes/m3_local_llm.py`](../../../research/spikes/m3_local_llm.py), section 1).

## 1. What was measured before the plan

**How:** `research/spikes/m3_local_llm.py` (Python standard library only, Ollama over HTTP) on the sample from `research/spikes/m3_sample.sql`: all 53 substantive speeches of the 5599 family + 38 others, stratified by speech type, + 1 mostly in Russian — **92 speeches**. The prompt is draft v1 (section 5), the JSON schema is passed as `format`, one repair attempt, quote verification as in section 11. Model `qwen3:8b` (Q4_K_M), `think: false`, T = 0, RTX 4050 6 GB.

| What | Result |
|---|---|
| Valid output | **92 / 92** (100 %): 90 on the first attempt, 2 after repair |
| Quotes | 229: **exact 204 (89.1 %)**, snapped 16 (7.0 %), **rejected 9 (3.9 %)** — 5 too long (> 300 characters, but verbatim), 2 not found, 2 too short |
| Arguments per speech | 2.49 |
| Labels | pro 36, con 43, neutral 11, conditional 2, **unclear 0** |
| Target | the subject 79, procedure 10, another bill 3 |
| Masking | applied in 32 of 92 speeches |
| Tokens per speech | input 1,720, output 526 |
| Time per speech | p50 **20 s**, p90 28 s; with a 4,096 context the model is fully in VRAM, ≈ 27.5 tokens/s; with an 8,192 context (4 long speeches) 84 % in VRAM, ≈ 14 tokens/s and 40–274 s |
| M3 set (421 speeches) | ≈ 2.5 h at k = 1; the full corpus ≈ 5 days at k = 1 |

**Stance against the speaker's own vote** (a cheap indicator, not accuracy: a person can criticise and still vote «за», "for"). 67 speeches labelled pro / con whose speaker voted «за» / «проти» / «утримався» ("for" / "against" / "abstained") on the subject of the same debate:

| Debate | Stance as the attitude to the subject under consideration | As the attitude to the law itself |
|---|---|---|
| bill (R1, R2) | 26 / 35 (74 %) | the same |
| resolution cancelling the decision | **2 / 18 (11 %)** | **16 / 18 (89 %)** |
| amendment | 10 / 14 (71 %) | 4 / 14 (29 %) |

**Conclusions for the design:**
1. **Technically, a local model is fit for the job:** structured output is almost always valid, and quote verification works (rejected 3.9 % < 5 %). Trimming verbatim over-long quotes to a sentence boundary would remove 5 more of the 9 rejections.
2. **In debates on cancellation the model, despite the prompt, judges the law, not the resolution** (89 % vs 11 %). So in `CANCEL` the subject of the stance is the law itself, and the sign with respect to the vote on the resolution comes from polarity −1 in code (sections 4–5).
3. **The model does not say `unclear`** (0 of 92): it is overconfident; it reads sarcasm literally («давайте створимо ББО — бюро боротьби з олігархами», "let's create the BBO, a bureau for fighting oligarchs"); in `claim` it adds what was not said («не відповідає реальним загрозам національній безпеці», "does not match the real threats to national security"); 54 of 229 `claim`s begin with «Промовець…» ("The speaker…"). Quote verification does not catch this → the faithfulness of `claim` has to be evaluated separately (section 14), and the 8B model's conclusions must not be shown on the site.
4. **The model "corrects" the transcript:** it removes typos («в визначатиметься»), cuts words short («ол» instead of «олігархом»), inserts Latin letters («частina»); `snapped` and the folding of Latin look-alike letters cover this.
5. **On a 6 GB GPU**, run with a 4,096 context, and handle long speeches (> ≈ 900 words) separately or in the cloud.

**Stability** (the first speeches of the sample, all from the 5599 family):

| Setting | Result |
|---|---|
| T = 0, 3 runs × 10 speeches | labels identical in 10 of 10, but **not a single response matched verbatim** (GPU non-determinism): k > 1 at T = 0 adds almost nothing |
| T = 0.7, 3 runs × 15 speeches | all three runs unanimous in 9 of 15; mean agreement 0.87; the label "jumps" pro ↔ con in 3 speeches, con ↔ conditional in 2, pro ↔ conditional in 1. Valid 45 / 45, rejected 3.3 % |
| Match with the speaker's own vote on the same 15 | one run at T = 0: 6 / 9; majority of 3 at T = 0.7: 8 / 10; unanimous only: 5 / 6 |

The speeches where the label "jumps" are the same ones where the label at T = 0 disagreed with the vote (Hetmantsev, Herashchenko). So agreement does flag the doubtful cases. 15 speeches show a direction, not proof; E5 at M4 measures this on G2.

### Quick test of the second draft (2026-10-31)

30 speeches on 5599 (first reading 7, second reading 10, cancellation 10, alternatives 3; `research/spikes/m3_quick_test/`). The second draft (`--prompt draft2`): `claim` impersonal and without speculation, irony is not a demand, `unclear` is a normal answer, `target = subject`, an explicit "subject of the stance" (for cancellation, the law, with pro / con explained through the cancellation). There is no gold set yet, so the comparison is against my (Claude's) reading of the same speeches in masked form, done **before** looking at the model's answers. It is a guide for debugging, not accuracy.

| | Draft 1 | Draft 2 |
|---|---|---|
| Label matches the reading (26 speeches; 4 have the wrong amendment, see below) | **20 / 26** | 17 / 26 |
| pro / con / other | **21 / 26** | 18 / 26 |
| First / second reading / cancellation / alternatives | 7/7, 3/6, 8/10, 3/3 | 6/7, 3/6, 7/10, 2/3 |
| pro ↔ con errors | 1 | 3 |
| `target` | bill 27, procedure 3 | **other_bill 21**, procedure 8, subject 1 |
| `claim` starting with «Промовець…» | 16 / 76 | **0 / 80** |
| Rejected quotes (with trimming and look-alikes) | 2 / 76 | **1 / 80** |
| `unclear` | 0 | 0 |

**Lessons:**
1. **Change the prompt one edit at a time and measure each.** The `claim` style got fixed, but the labels got worse.
2. **Do not rename `target = bill`:** with `subject`, the 8B model chose `other_bill` («про інший законопроєкт», "about another bill") in 21 of 30 cases, although the speeches are about 5599 itself.
3. **For cancellation, no explanation through a double negative.** The first draft already judges the law (8 / 10), and «pro — проти скасування, con — за скасування» ("pro: against the cancellation, con: for the cancellation") flipped two unambiguous speeches of «ні постановам про скасування» ("no to the cancellation resolutions") to `con`. «Предмет позиції: закон № N» ("Subject of the stance: law No. N") is enough.
4. **The model does not recognise procedural speeches:** of 6 speeches about the Rules of Procedure and procedure it labelled only one `procedure`, and it gives all of them a "for" or "against" label; `unclear`, never. The code rule "`target ≠ bill` → no stance on the law" gives 22 / 26 instead of 21 / 26, but the main thing is to teach the model `procedure`. The next prompt edit: examples of procedural speeches.
5. **A data defect from M1:** the committee reporter's speeches on amendments are attached to the **previous** amendment, in all 11 such speeches of 5599 (speaks about amendment 43 → recorded as 38, about 344 → 271). So both the subject of the stance and the "own vote" are wrong for them. Fix in `debates` before analysing amendments.

### Prompt v1, one edit at a time (2026-10-31)

The same 30 speeches and reading; each draft = the previous accepted one + **one** edit (`research/spikes/m3_local_llm.py`, `--prompt draft3…draft6`; `compare.py`). On this machine that day the model was 76–78 % in VRAM (other programs held the rest), hence 11–15 tokens/s and ≈ 40 s per speech; do not compare the timings with 2026-10-25. The sample predates the fix of attaching speeches to amendments (stage B), so the 4 speeches with the wrong amendment are, as before, not counted (26 of 30).

| Draft | Edit | Label | pro / con / other | pro ↔ con errors | With the rule "`target ≠ bill` → unclear" | Procedural (of 6) | Measured separately | Decision |
|---|---|---|---|---|---|---|---|---|
| draft1 (rerun) | — | 19 / 26 | 20 / 26 | 2 | 23 / 26 | 3 | `claim` «Промовець… / вважає» ("The speaker… / believes") 17 / 76 | baseline |
| draft3 | `claim` style | 19 / 26 | 20 / 26 | 2 | 21 / 26 | 2 | 0 / 77 | **accepted** |
| draft4 | + procedural speeches | 19 / 26 | 21 / 26 | 2 | 22 / 26 | 3 | 3 runs at T = 0.7, 9 speeches: `procedure` 7 → **15** of 27 runs, by majority 2 → 4 of 6 | **accepted** |
| draft5 | + «Предмет позиції: закон № N» (cancellation) | 20 / 26 | 22 / 26 | 1 | 23 / 26 | 2 | 3 runs at T = 0.7, 10 speeches on cancellation: 8 / 10 = 8 / 10, individual runs 24 / 27 = 24 / 27 | **not accepted**: does not change what it targets |
| draft6 = v1 | draft4 + irony is not a demand | 20 / 26 | 21 / 26 | **0** | 23 / 26 | 2 | the sarcasm «створити бюро боротьби з олігархами» ("create a bureau for fighting oligarchs", #2) is no longer retold as a demand | **accepted** |

The rerun of the first draft reproduced within noise (in the session on the morning of 2026-10-31: 20 / 26 and 21 / 26). A difference of 1–2 speeches between drafts is the noise of a single run, so the doubtful edits (2 and 3) were checked with three runs at T = 0.7, but only on the speeches where the drafts disagreed or that the edit targets.

**What remained beyond the 8B model** (and what the prompt did not fix): speeches hundreds of words long about the opposition's right to amendments and about violations of the Rules of Procedure are still taken by the model as speeches about the bill (#8, #10); in debates on cancellation the rationales can contradict themselves («виступає за ухвалення закону», "speaks for passing the law", while the label is `con`); the model never says `unclear`. The code rule "`target ≠ bill` → no stance" adds 1–3 matches, but sometimes takes away an explicit stance: «скасувати закон через порушення Регламенту» ("cancel the law because of the violation of the Rules of Procedure", #23) may be called `procedure` by the model.

**v1 on all 92 speeches of the sample** (`--prompt draft6`, T = 0): valid output **92 / 92** (87 on the first attempt, 5 after repair); labels pro 40, con 43, neutral 6, conditional 3, unclear 0; `target`: bill 80, procedure 8, other_bill 4 (first draft: 79 / 10 / 3); 2.53 arguments per speech; p50 37 s (the model not fully in VRAM).

**Quotes got worse:** exact 202 (86.7 %), snapped 17 (7.3 %), **rejected 14 (6.0 %)** — 8 `not_found` (mostly a paraphrase instead of a quote; in one, the model left out the `[ПРОМОВЕЦЬ]` marker: «правка 77 не голосувалася», "amendment 77 was not put to a vote"), 4 `too_long` (not verbatim, 300–528 characters, despite «до 40 слів», "up to 40 words"), 1 `too_short`, 1 `ellipsis`. `QuoteVerifier` (C#) on the same outputs gives the same verdicts for 232 of 233 (it finds one quote verbatim in another paragraph, `relocated`), i.e. 5.6 %. The first draft had 3.9 %, and ≈ 1.7 % with the current trimming of verbatim over-long quotes. On the 30 speeches the jump appeared together with edit 1 (`claim`): 0 / 76 → 4 / 77, then 2–3 for every draft. **v1 does not pass the "rejected ≤ 5 %" gate on the sample.** What next (next session, before stage H): (1) run draft1 and draft3 on the 92 to make sure the cause is the `claim` edit and not noise; (2) if so, a separate edit about the quote (it is a verbatim fragment, not a paraphrase of the `claim`, no longer than 40 words), with a measurement; (3) in code, let a quote skip a mask marker (`[ПРОМОВЕЦЬ]`, `[ФРАКЦІЯ]`) during `snapped`.

**The cause is the `claim` edit** (2026-11-01, the same 92 speeches, T = 0, checked by the spike):

| Draft | Rejected | `not_found` | `too_long` | `too_short` | `ellipsis` |
|---|---|---|---|---|---|
| draft1 | **7 / 228 (3.1 %)** | 2 | 3 | 2 | 0 |
| draft3 (`claim` only) | 12 / 233 (5.2 %) | **9** | 1 | 1 | 1 |
| draft6 = v1 | 14 / 233 (6.0 %) | 8 | 4 | 1 | 1 |

`not_found` is mostly **not a paraphrase**: in 6 of 9 (draft3) and 6 of 8 (v1) cases all words of the quote are in the cited paragraph in the same order, but the model **skipped words in the middle** («нам необхідно збільшити рівень локалізації», "we need to raise the level of localisation", out of 6 words of the paragraph), and a short quote does not reach the 0.90 similarity (5 / 6 = 0.83); one more is verbatim, but in the neighbouring paragraph (C# accepts it as `relocated`, the spike does not). That is, after the edit «лише те, що сказано в абзаці з цитатою» ("only what is said in the paragraph with the quote"), the model fits the quote to the claim. The next edit (draft7 = v1 + a line about the quote: «суцільний фрагмент… не пропускаючи слів усередині, і не підганяй його під claim», "a contiguous fragment… without skipping words inside, and do not fit it to the claim") is measured on the same 92.

**draft7 not accepted** (2026-11-01; the run was stopped at 65 of 92 because the computer was noisy, so the comparison is on the same 65 speeches; do not compare the timings: the model was 85 % in VRAM, with power reduced):

| Draft | Rejected | `not_found` | Label (30 speeches) | pro ↔ con errors | Procedural (of 6) |
|---|---|---|---|---|---|
| draft1 | 4 / 160 (2.5 %) | 1 | — | — | — |
| draft3 | 8 / 162 (4.9 %) | 7 | — | — | — |
| v1 (draft6) | 10 / 164 (6.1 %) | 5 | 24 / 30 | 0 | 2 |
| draft7 | 8 / 168 (4.8 %) | 6 | 20 / 30 | **3** | 4 |

The edit did not remove what it targeted (`not_found` 5 → 6; a difference of 2 quotes is noise), and the labels got worse beyond noise (the acceptance rule: the match does not drop, and pro ↔ con errors do not increase). The prompt stays v1. What to try next: (1) remove from the `claim` edit only «лише те, що сказано в абзаці з цитатою» (it seems to be the part that ties the quote to the claim) and keep the impersonal style; (2) in code, accept as `snapped` a quote all of whose words are in the paragraph in the same order with one or two skipped (the page shows a contiguous transcript fragment anyway); this loosens the threshold, so it is the user's decision. The ≤ 5 % gate is counted on the M3 set; on 5599, v1 had 1.4 %.

### Prompt v2 = draft8 (2026-11-16)

draft8 is v1 whose `claim` edit no longer has «лише те, що сказано в абзаці з цитатою»; «нічого не додавай» ("add nothing") and the impersonal style remain (spike hash `34c4d9e134be6743`). The sample: 94 speeches after the fix of attaching speeches to amendments, T = 0, both drafts on the same day. The model was 78–85 % in VRAM (other programs held the rest), so do not compare the timings of draft8 and v1.

| Draft | Rejected | `not_found` | Valid on the first attempt | Label (30 speeches) | With the rule "`target ≠ bill` → unclear" | pro ↔ con errors | Procedural (of 6) |
|---|---|---|---|---|---|---|---|
| v1 (draft6) | 12 / 242 (5.0 %) | 11 | 87 / 94 | 23 / 30 | 25 / 30 | 1 | 2 |
| draft8 | **5 / 240 (2.1 %)** | **3** | 92 / 94 | 23 / 30 | 24 / 30 | 1 | 3 |

Half as many quotes are rejected, `not_found` 11 → 3: the model no longer fits the quote to the claim. The labels are within noise: the drafts disagree on 4 speeches of 30, 2 in favour of each (one pro ↔ con flip each, both in debates on cancellation). "24 / 30 with the rule" is an artefact of the comparison: in #23 draft8 matches the reading exactly (`con` / `procedure`), but the code rule turns it into `unclear`, while the reading stays `con`; if the rule is applied to the reading too, draft8 is 25 / 30 and v1 is 24 / 30.

**Faithfulness of `claim` to the quote** is not measured by quote verification, and the removed phrase was about exactly that. On 12 speeches (≈ 33 arguments in each draft), by eye: v1 has 2 claims that the quote does not support («посилити АМКУ», "strengthen the Antimonopoly Committee", with a quote about removing the chair; «порушує Конституцію», "violates the Constitution", with a quote about the «трійку», "troika"), draft8 has 1 (a quote about downsizing the SBU for a claim about the reporter's experience) and 2 claims with added details (a date, «низький рівень підготовки», "a low level of preparation"). No visible degradation, but this is not a measurement; that will come from the manual review of 5599 (`arg*_faithful`, `gross_error`).

**Accepted as prompt v2** (`speech-analysis.v2`, version 2.0.0): the acceptance rule is met, and the rejected quotes leave a margin under the ≤ 5 % gate. v1 stays in `PromptCatalog` so that the v1 runs in the database (5599, T = 0) can still be read by the reports and `verify-quotes`; `analyze` and the pages take `PromptCatalog.Current`.

### The M3 set with prompt v2 (2026-11-16 … 17)

`analyze --set m3 --runs 3 --temperature 0.7`: 21 families, 401 speeches, 1,203 calls (stopped at 587 and resumed the next day without losses). Report: [eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md](../../../eval/reports/en/2026-11-17-77e5ee5-speech-analysis-v2-qwen3-8b-t0.7.md).

| What | Result |
|---|---|
| Valid output | **1,203 / 1,203**: 1,184 on the first attempt, 19 after repair |
| Quotes | 3,039 arguments: exact 2,656, snapped 253, **rejected 130 (4.3 %)** — `too_long` 54, `not_found` 52, `too_short` 16, `ellipsis` 8 |
| Stances | pro 199, con 143, conditional 11, neutral 8, unclear 40 (of them `procedure` 26, `other_bill` 9, runs disagree 5) |
| Agreement of runs | 3 of 3: 327 speeches (82 %), 2 of 3: 69 |
| Match with the speaker's own vote (relative to the bill) | R1 91 %, R2 77 %, amendments 65 %, cancellation 70 % (relative to the subject of the vote: 30 %, which confirms polarity −1) |
| Time | p50 27.9 s per call, 9.8 GPU hours (the model 82–85 % in VRAM), $0 |

**The automatic gates are passed** (invalid 0 % ≤ 1 %, rejected 4.3 % ≤ 5 %). There are more rejections than in the draft8 measurement (2.1 % at T = 0): sampling at T = 0.7 gives more over-long quotes, and that is now the main cause, not `not_found`.

**Defects visible in the report's examples** (what to look for during the manual review):
1. **Truncated claims**: «Фракція », «Державні компанії, такі як НАК » ("Faction ", "State companies such as NAK "): the model puts a `"` quotation mark inside the string, and schema-constrained decoding closes the string there. ≈ 10–20 of 3,039 (claims ending in a space: 9). A possible remedy is in the prompt («» quotation marks); that is a new prompt version, with a measurement.
2. **The quote does not support the claim** (cancellation of the whistleblower law, #5: «повторення репресій 30-х», "a repeat of the repressions of the 1930s", with a quote about the status of anonymous informers).
3. **Questions retold as demands** (#10: «Потрібно залучити СБУ…», "The SBU must be brought in…", from a question to the reporter), although the prompt says to return an empty list.
4. **Argument polarity**: a description of the problem the law solves is labelled `con` in a speech in support (#6).
5. **Contradictory rationale in cancellation** (#5: «проти скасування», "against the cancellation", while the label is `con` on the law): a known defect from section 1; the label is correct.

### Manual review of 5599 (2026-11-29)

The CSV with the verdicts is `eval/review/5599-speech-analysis-v2-qwen3-8b-t0.7.csv` (54 speeches), the rules are in [docs/en/manual-review.md](../manual-review.md). How it was done: the owner went through rows 1–15 together with Claude, and the rules were worked out on them (the line between procedure and substance, a gross error judged by what the site shows, the tags `polarity`, `flip`, `def:procedure`, `def:cancel`). Rows 16–54 were proposed by eight Claude subagents under those rules, 4–5 rows each; the owner read their reports and decided the disputed questions. So this is a review in which Claude proposes the verdicts and a person confirms them, not independent labelling. Besides, 5599 is a dev set: v1 and v2 were tuned on it (all 30 quick-test speeches are among these 54) and the rules were worked out on it. The numbers below are therefore optimistic, and they are not used for the README or for comparing prompt versions (manual-review.md, "Dev set and the number for the report").

| What | Result (95 % Wilson interval) |
|---|---|
| Stance matches (`procedure` and `other_bill` → `unclear`) | 43 / 54 = 80 % [67–88 %]; `pro` ↔ `con` mixed up in 4 speeches |
| `target` matches | 49 / 54 = 91 % [80–96 %] |
| **Gross errors** | **14 / 54 = 26 % [16–39 %]**: rows 5, 9, 13, 19, 25, 26, 37, 38, 39, 43, 47, 50, 53, 54 |
| The quote supports the claim | `yes` 78 / 144 = 54 % [46–62 %], `partly` 49, `no` 17 |
| Procedural arguments with polarity `pro` / `con` (`polarity`) | 60 / 144 = 42 % [34–50 %] |
| Substantive arguments with reversed polarity (`flip`) | 8 / 144 = 6 % [3–11 %] |
| Difference of definition (`def:procedure` / `def:cancel`) | 1 / 3 |

| Group | Speeches | Stance matches | Gross errors |
|---|---|---|---|
| First reading and alternatives | 10 | 9 | 2 |
| Second reading, discussion | 12 | 8 | 2 |
| Second reading, committee amendments | 13 | 11 | 2 |
| Cancellation (`CANCEL`) | 19 | 15 | **8** |
| Runs agree 3 / 3 | 42 | 36 | 6 |
| Runs agree 2 / 3 | 12 | 7 | **8** |

**The M3 gate "manual review of 5599 without gross errors" is not passed.** Causes of the gross errors (one row can have several):
1. **Double negation in the cancellation debates**: 8 of 19 speeches (37, 38, 39, 43, 47, 50, 53, 54). The model was given the resolution as the subject, and the prompt does not say that the stance is towards the law. In rows 47 and 53 the label describes the attitude to the resolution (`def:cancel`), and the stance on the site is reversed. In rows 37, 38, 39, 43 and 54 the label is right, but the rationale or an argument reverses the speaker's attitude to the resolution. A separate line «Предмет позиції: закон № 5599» was tested earlier only on the labels of 10 speeches and not accepted (§5). The rationale and the arguments were not measured then.
2. **Sarcasm retold as the speaker's real view**: rows 5, 9, 38 («ББО», «глибоке занепокоєння Путіну», «Гончаренко Центри»).
3. **The stance reversed in a long or procedural speech**: rows 13 and 19. In row 19 the speech is about removing the chair, and the model read it as "against the law".
4. **Inverted word order in the Rules formula**: rows 25, 26. The model read «відхиленими вважаються поправки X…» ("deemed rejected are amendments X…") as the rejection of the committee's own amendment.
5. **Someone else's view given as the speaker's**: row 50. The co-reporter retells the resolutions' authors, and the model dropped «як зазначає більшість авторів» ("as most authors note"). The prompt's ban on «вважає» ("believes") in `claim` probably pushes it there.

Other defects that are not gross errors: the quote is often taken from the sentence next to the one that carries the claim (hence 34 % `partly`). The model almost never follows the rule "procedure → empty list of arguments": in 12 procedural speeches it returned arguments with polarity every time. In three rows `text` merges two speeches (rows 14, 15, 16; a data defect, not a model error).

**What follows.** Without changing the prompt, in code:
- do not show a conclusion when the runs disagree (`2/3`). On the dev set this would remove 8 of the 14 gross errors at the cost of 12 of 54 speeches;
- in the MCP filter by polarity, ignore the arguments of speeches whose `target ≠ bill` (the owner's idea). It will not help fully, because the model sometimes gets `target` wrong too (row 11), but it closes most `polarity` cases;
- in `CANCEL`, flag a label that contradicts most of the argument polarities (would catch row 53).

Candidates for prompt v3, each as a separate edit measured on a held-out sample:
- the subject of the stance in `CANCEL` (measuring the rationale and arguments too, not only the label);
- sarcasm;
- an empty list for procedure;
- the Rules formula in amendment speeches;
- attribution of other people's views in `claim`;
- the `procedure` rule from manual-review.md instead of "mostly".

The claims cut off at `"` quotes (defect 1 above) also remain.

## 2. Scope of M3

**In scope:**
- `Rada.Analysis` with `IChatClient` (Ollama): prompt v1, structured output, k runs, a cache, limits on calls and time;
- speaker masking, quote verification, the final stance: pure logic in `Rada.Core/Analysis`;
- migration 0009, the `analyze` and `verify-quotes` commands, analysis fields on the pages and the site;
- a run on 5599 and 20 bills (421 speeches), a report in `eval/reports/`.

**Out of scope** (M4–M5): accuracy on G2, baselines and E1–E5 in Python, "said ↔ voted" discrepancies, the argument map, a full pass over the corpus.

**The M3 set** (`--set m3`): 5599 (53 substantive speeches) and 20 families, two from each of the 8 largest rubrics of the bill register and one from each of the other four. Conditions: 10–80 substantive speeches of up to 1,500 words, at least one decisive vote; the order within a rubric is by `md5(family_key || ':m3-bills')`, so the choice is reproducible. In total **421 speeches, ≈ 79 thousand words** (2026-10-25). After the fix of attaching speeches to amendments (stage B) and with speeches shorter than 25 words cut off: **401 speeches, 78.6 thousand words** (2026-11-01; 5599: 54); the counts in the table are as of 2026-10-25.

| Rubric | Families (speeches) |
|---|---|
| Правова політика (legal policy) | 3450 (50), 5156 (31) |
| Економічна політика (economic policy) | 1053 (51), 1109 (12) |
| Галузевий розвиток (sectoral development) | 2289 (18), 2428 (10) |
| Соціальна політика (social policy) | 2494 (19), 3663 (25) |
| Безпека і оборона (security and defence) | 1011 (10), 9158 (15) |
| Державне будівництво (state building) | 2572 (12), 3913 (12) |
| Організаційні питання (organisational matters) | 2153 (10), 6156 (18) |
| Установчі повноваження (constituent powers) | 3856 (10), 9131 (13) |
| Гуманітарна політика (humanitarian policy) | 3952 (22) |
| Двосторонні міжнародні угоди (bilateral international agreements) | 0115 (10) |
| Багатосторонні міжнародні угоди (multilateral international agreements) | 0008 (10) |
| Інші (заяви, звернення) (other: statements, appeals) | 5382 (10) |

## 3. Code structure

| Where | What | Why there |
|---|---|---|
| `Rada.Core/Analysis/` | `SpeakerMask` (masking with a position map), `QuoteNormalizer`, `QuoteVerifier`, `StanceTally` (majority, agreement), `AnalysisInput` (renders the model's message), the output contract `SpeechAnalysisOutput` | pure deterministic logic, unit tests without a database or a model |
| `Rada.Analysis/` | `Prompts/speech-analysis.v1.md` and `.schema.json` (embedded resources, exported from the spike), `SpeechPrompt` / `PromptCatalog` (version, SHA-256), `AnalysisSettings`, `SpeechAnalyzer` (the call, one repair attempt), `OllamaChatClient` (`IChatClient` over `/api/chat`) | **the only place with an LLM** (AGENTS.md) |
| `Rada.Core/Analysis/` (in addition) | `AnalysisScope` (speech types, 25–1,500 words, the M3 set), `SpeechVerdicts` (a speech's runs → verified arguments and stance) | pure logic |
| `Rada.Data/Analysis/` | `AnalysisStore`: the speech queue, writing runs, configurations, `stances`, `arguments`; migration `0009_analysis.sql` | one store per stage |
| `Rada.Pipeline/Analysis/` | `AnalyzeStage`, `VerifyQuotesStage`, `PreparedSpeech` (masking, rendering, `input_hash`); the `analyze` and `verify-quotes` commands; the analysis section in `report` (stage H) | CLI |
| `Rada.Core/Pages` | `SpeechAnalysisPage` in `SpeechPage` | page contract |
| `tests/Rada.Analysis.Tests` | a fake `IChatClient`, the schema from types, the prompt hash | a new test project |

**Packages (2026-11-01):** only `Microsoft.Extensions.AI.Abstractions` 10.5.2 (`IChatClient`, `ChatOptions`, `UsageDetails`). It was already in the build transitively through Aspire.Hosting, so nothing was downloaded, and NuGet audit was already checking it. Instead of `OllamaSharp`, our own `OllamaChatClient` (≈ 100 lines over `HttpClient`): it passes exactly what was measured in the spike (the schema as `format`, `ReasoningEffort.None` as `think: false`, `num_ctx`, `seed`) and returns the tokens. `Microsoft.Extensions.AI` (`UseOpenTelemetry`, `GetResponseAsync<T>`) is not needed: the schema is an embedded file, and parsing and repair live in `SpeechAnalyzer`. OllamaSharp or a cloud client can be put behind the same `IChatClient`. We install no cloud SDKs (section 15).

## 4. Model input and masking

**The user message** (rendered by `AnalysisInput`, deterministically):

```
Предмет розгляду: № 5599 — Проект Закону про запобігання загрозам національній безпеці, …
Етап: перше читання
Тип виступу: обговорення

Промова:
[p1] Шановні колеги, депутатська група [ФРАКЦІЯ] обов'язково підтримає законопроект проти олігархів. …
[p2] …
```

*Translation for the reader:* «Предмет розгляду» is the subject under consideration, «Етап: перше читання» is "Stage: first reading", «Тип виступу: обговорення» is "Speech type: debate", «Промова» is "Speech"; paragraphs are numbered `[p1]`, `[p2]`…, and the faction name is masked as `[ФРАКЦІЯ]` ("[FACTION]").

For a speech on an amendment the subject is «поправка № N до законопроєкту № …» ("amendment No. N to bill No. …"), and the stance is on the amendment. For a **resolution cancelling a decision** the stance is on **the law itself**, because that is how the model reads these speeches (section 1: 89 % vs 11 %). The input is the same as for any subject (`Предмет розгляду: № 5599-П — Проект Постанови про скасування рішення … (№5599)`): a separate line «Предмет позиції: закон № 5599» ("Subject of the stance: law No. 5599") was tested and **not accepted**: on 10 speeches on cancellation it changed nothing (8 / 10 both with and without it, 3 runs each; section 1). No explanation of pro / con through the cancellation: the 8B model confuses such a double negative (quick test of the second draft). The sign with respect to the vote on the resolution comes from polarity −1 in code (algorithms §5), and on the page the stance is labelled «щодо закону № 5599» ("on law No. 5599").

**Masking** (`SpeakerMask`, the same rules for everyone; implemented 2026-10-31):
- the speaker's surname in all variants from `person_names`, in any grammatical case (up to two final vowels, «й» or «ь» are dropped: «Веніславськ-ого»; «і» in the last syllable of a word ending in a consonant alternates with «о»: «Федір → Федора»), capitalised, together with the first name, patronymic or initials next to it → a single `[ПРОМОВЕЦЬ]` ("[SPEAKER]"). A first name on its own, without the surname, is not masked: it may be another person. In the spike, «-ий» in oblique cases was not masked;
- names of the convocation's factions and groups (from `rada_factions`, `FactionNames.ShortName`) → `[ФРАКЦІЯ]`: in quotation marks, always («"Голос"», «"Партія "За майбутнє"»); after «фракція / група / партія» ("faction / group / party"), if capitalised («фракція Голос», but not «групами голоси»); a multi-word name wherever it is written as a name («Слуга народу», but not «відповідальність за майбутнє країни», "responsibility for the country's future"); an acronym of initials if it has at least three letters («ОПЗЖ»; not «ЄС», which is also the European Union). «Голос», «Довіра», «Батьківщина» without quotation marks are ordinary words ("voice", "trust", "homeland"), and we leave them alone;
- names of other people (Zelenskyi, Yermak) are content and stay;
- masking returns a map "position in the masked text → position in the original". The quote is checked against the text the model saw, and the **original** fragment is stored, with exact offsets in `segments.text`.

A limitation worth naming honestly: the content also gives the speaker away («наша фракція підтримає», "our faction will support"; «як опозиція…», "as the opposition…"). This is not masked, because masking it would destroy the speech. The effect of masking is measured by E2 (M4).

**Length:** speeches over 1,500 words (60 of 20,110, 0.3 %) are not one speech but dozens of utterances by one person in an amendment marathon (the budget 10037/10038, 2178). In v1 they get the status `skipped: too_long`, and on the site «не аналізувалась» ("not analysed"). Splitting them into parts is a separate decision after M4.

## 5. Prompt

Files `src/Rada.Analysis/Prompts/speech-analysis.v<N>.md`, with a semantic version in the header (`1.0.0`, `2.0.0`). The hash is SHA-256 of the system prompt, the message template, the JSON schema and the masking rules; it goes into every run and into the cache key. The prompt is in Ukrainian: that way the model writes `claim` and `rationale` in Ukrainian without switching languages.

**Prompt v2** (2026-11-16, `speech-analysis.v2.md`, version `2.0.0`, spike `--prompt draft8`, spike hash `34c4d9e134be6743`) is v1 below without «лише те, що сказано в абзаці з цитатою,» in the `claim` rule; the schema is the same. Why: section 1.

**Prompt v1** is draft 1 with three accepted edits (spike: `--prompt draft6`, spike hash `a87bebad693fc232`; in `Rada.Analysis` the hash will be computed by `PromptCatalog`). The user message is as in draft 1 (section 4, `AnalysisInput`):

```
Ти читаєш одну промову у Верховній Раді України і відповідаєш JSON за заданою схемою.

Завдання: виписати до трьох головних аргументів промовця з дослівними цитатами і визначити його позицію щодо предмета розгляду.

Правила:
1. Спирайся лише на текст промови. Не використовуй знань про людей, партії чи подальшу долю законопроєкту. Ім'я промовця і назви фракцій приховано позначками [ПРОМОВЕЦЬ] і [ФРАКЦІЯ].
2. Аргументи (arguments) — від 0 до 3 найважливіших тверджень промовця по суті предмета розгляду:
   - claim: до 200 символів, українською, безособово — саме твердження, без слів «промовець», «депутат», «вважає», без оцінок; лише те, що сказано в абзаці з цитатою, нічого не додавай;
   - polarity: pro — на користь ухвалення предмета розгляду, con — проти, neutral — ні те, ні інше;
   - quote.paragraph: номер абзацу, з якого цитата (p1, p2, …);
   - quote.text: ДОСЛІВНИЙ фрагмент цього абзацу від 4 до 40 слів — скопіюй символ у символ, без змін, перекладу, скорочень і без «…» всередині.
   Іронію, сарказм і риторичні пропозиції не переказуй як справжні вимоги: передай, що промовець насправді стверджує.
   Якщо аргументів по суті немає (подяка, процедура, запитання) — поверни порожній список.
3. Позиція (stance) — щодо предмета розгляду, названого нижче:
   - rationale: до 300 символів, українською, лише з того, що сказано;
   - evidence: номери абзаців, на яких ґрунтується позиція;
   - target: bill — промова про зміст предмета розгляду; procedure — промова здебільшого про те, як розглядати, а не про зміст: дотримання Регламенту, порядок і спосіб розгляду (скорочена процедура, розгляд поправок, стаття Регламенту), зміна порядку денного, дії чи відсторонення головуючого, право на виступ, прохання поставити щось на голосування чи оголосити перерву; other_bill — по суті про інший законопроєкт чи іншу тему;
   - label: pro — закликає підтримати; con — закликає не підтримувати, відхилити, повернути; conditional — підтримує за умови (наприклад, «за основу, якщо до другого читання…»); neutral — пояснює чи інформує без підтримки чи заперечення; unclear — з тексту не визначити.
   Якщо сумніваєшся — unclear. Не вгадуй.
4. Не приписуй промовцю мотивів і не оцінюй його.
```

<details>
<summary>English translation of prompt v1, for the reader only (the model receives the Ukrainian text above; this translation is not part of the prompt or its hash)</summary>

```text
You are reading one speech in the Verkhovna Rada of Ukraine and answer with JSON following the given schema.

Task: write out up to three main arguments of the speaker with verbatim quotes and determine the speaker's stance on the subject under consideration.

Rules:
1. Rely only on the text of the speech. Do not use knowledge about people, parties or what later happened to the bill. The speaker's name and the faction names are hidden by the markers [ПРОМОВЕЦЬ] and [ФРАКЦІЯ].
2. Arguments (arguments): from 0 to 3 of the speaker's most important claims on the substance of the subject under consideration:
   - claim: up to 200 characters, in Ukrainian, impersonal: the claim itself, without the words "speaker", "deputy", "believes", without evaluations; only what is said in the paragraph with the quote, add nothing;
   - polarity: pro — in favour of adopting the subject under consideration, con — against, neutral — neither;
   - quote.paragraph: the number of the paragraph the quote comes from (p1, p2, …);
   - quote.text: a VERBATIM fragment of this paragraph, 4 to 40 words long: copy it character for character, without changes, translation or shortening, and without "…" inside.
   Do not retell irony, sarcasm and rhetorical proposals as real demands: convey what the speaker actually asserts.
   If there are no arguments on the substance (thanks, procedure, a question), return an empty list.
3. Stance (stance): on the subject under consideration named below:
   - rationale: up to 300 characters, in Ukrainian, only from what is said;
   - evidence: the numbers of the paragraphs the stance is based on;
   - target: bill — the speech is about the content of the subject under consideration; procedure — the speech is mostly about how to consider it rather than about the content: compliance with the Rules of Procedure, the order and manner of consideration (shortened procedure, consideration of amendments, an article of the Rules of Procedure), changes to the agenda, actions or removal of the chair, the right to speak, a request to put something to a vote or to announce a break; other_bill — in substance about another bill or another topic;
   - label: pro — calls to support; con — calls not to support, to reject, to return; conditional — supports on a condition (for example, "as a basis, if by the second reading…"); neutral — explains or informs without supporting or objecting; unclear — cannot be determined from the text.
   If in doubt — unclear. Do not guess.
4. Do not ascribe motives to the speaker and do not evaluate the speaker.
```

</details>

It differs from draft 1 in three lines: `claim` (edit 1), `target` (edit 2) and the sentence about irony (edit 4). Edit 3 («Предмет позиції: закон № N» for cancellation) was measured and not accepted. The numbers for each edit are in section 1. After M3, every prompt change means a new hash and a new report in `eval/reports/`.

## 6. Output schema from C# types

```csharp
// Rada.Core/Analysis — the order of properties is the order of generation:
// arguments and the rationale come before the label, so the verdict follows the reading.
public sealed record SpeechAnalysisOutput(IReadOnlyList<ArgumentOutput> Arguments, StanceOutput Stance);
public sealed record ArgumentOutput(string Claim, ArgumentPolarity Polarity, QuoteOutput Quote);
public sealed record QuoteOutput(string Paragraph, string Text);
public sealed record StanceOutput(string Rationale, IReadOnlyList<string> Evidence, StanceTarget Target, StanceLabel Label);
public enum StanceLabel { Pro, Con, Conditional, Neutral, Unclear }       // snake_case in JSON
public enum StanceTarget { Bill, Procedure, OtherBill }
public enum ArgumentPolarity { Pro, Con, Neutral }
```

- The call: `chatClient.GetResponseAsync<SpeechAnalysisOutput>(messages, options)`. Microsoft.Extensions.AI generates a JSON schema from the types and passes it as `ResponseFormat` (Ollama: `format`, Claude: `output_config.format`).
- The schema from the types is pinned by a snapshot test: a type change = a prompt hash change = a new report.
- Difference from algorithms §7: the arguments come before the stance, and `target` has three values: `bill` (about the subject of the stance, whatever it is: a bill, a law or an amendment), `procedure`, `other_bill`. The code knows what exactly the subject is. Do not rename `bill`: with `subject` the 8B model gets confused (section 1, quick test).
- **Validation after the schema** (`OutputValidator`): the paragraphs `pN` exist, at most 3 arguments, lengths of `claim` ≤ 200 and `rationale` ≤ 300. Invalid output → one repair attempt with the error text; a second failure → `status = invalid`, and we invent nothing.

## 7. Runs, k and agreement

- **Temperature.** Since API version 2026-10-21 Claude does not accept `temperature` / `top_p` / `top_k` (400), and the `AsIChatClient()` adapter silently ignores them. So the "temperature 0" of algorithms §7 is impossible in the cloud: k runs are k samples with the defaults. With Ollama the temperature can be controlled; at T = 0 the runs are identical and agreement says nothing, so for k > 1 locally, T = 0.7 (the numbers are in section 1).
- **The label** is the majority of k; a tie → `unclear`. `agreement` = the share of runs with this label (stored as `agreement_runs / total_runs`, e.g. 3/3). A `pro` / `con` stance with agreement < 0.6 is lowered to `unclear` (as in algorithms §7).
- **Arguments** are not merged across runs (that needs clustering, which is M5). The page gets the arguments of a representative run: one with the same label as the final one, with the most verified quotes, and on a tie the lower `run_no`. The arguments of all runs stay in the database for statistics.
- **k:** **3 at T = 0.7** for the M3 set, an overnight run (the user's decision of 2026-10-31); 5 for the evaluation subsample (E5) at M4.

## 8. Cache and idempotency

- **Cache key:** (`input_hash`, `model`, `settings_hash`, `run_no`). As implemented: `prompt_hash` = SHA-256 of the version, the system prompt and the minified schema (line breaks normalised, so a checkout on Windows does not change the hash); `input_hash` = SHA-256 of `prompt_hash` and the user message, which already contains the subject, the stage, the speech type and the masked paragraphs; `settings_hash` = SHA-256 of the settings JSON (`{"temperature":0.7,"think":false,"seed":42}`; run n gets seed 42 + n − 1, like run n − 1 in the spike). The speech's `text_hash` is stored too, for traceability.
  Why not just `text_hash`: the same speech in a different context (a different subject, changed masking) is a different input.
- **`analyze` skips** runs with the same key and the status `ok` or `invalid` (output that is still invalid after repair would cost the same with the same settings and would most likely repeat): a repeated launch makes 0 calls. An `error` (a connection failure, a timeout) is retried by the next launch. An interrupted launch continues from where it stopped, because every run is written immediately.
- **No FK to `speeches` and `segments`.** `debates` rebuilds speeches day by day (`DELETE FROM debates … CASCADE`), so an FK with a cascade would destroy analyses already paid for. Runs are attached to `speech_id` + `input_hash` and are "picked up" again when the speech comes back unchanged. Integrity is checked by `materialize`; the referencing columns do have indexes (the AGENTS.md rule).

## 9. Migration `0009_analysis.sql`

Implemented 2026-11-01: [`src/Rada.Data/Migrations/0009_analysis.sql`](../../../src/Rada.Data/Migrations/0009_analysis.sql), applied to the full database. Three tables, as in the original sketch, with these differences:

- **`analysis_runs`**: no `cost_usd` and `tokens_cached`, because the models are local only (section 15), and a new migration will add a column for the cloud if the cloud ever appears; there is no `skipped` status, because a speech over 1,500 words is visible from `speeches.words` and needs no empty run row; `created_at` is `timestamptz`, like the other technical times (`pipeline_runs`, `built_at`), not the Kyiv `timestamp` of the sources; an index by configuration (`model`, `prompt_hash`, `settings_hash`).
- **`stances`**: `target` is restricted to three values.
- **`arguments`**: `paragraph` is text, as the model named it (`p3`), not a number; a new column `note` (`trimmed`, `relocated` or both).

There is no FK to `speeches` / `segments` (section 8); `stances` and `arguments` reference `analysis_runs` with a cascade, and all referencing columns have indexes (AGENTS.md).

## 10. Pipeline commands

Implemented 2026-11-01:

```bash
dotnet run --project src/Rada.Pipeline -- analyze --bills 5599 --dry-run
dotnet run --project src/Rada.Pipeline -- analyze --bills 5599                                   # k = 1, T = 0
dotnet run --project src/Rada.Pipeline -- analyze --set m3 --runs 3 --temperature 0.7 --max-minutes 720
dotnet run --project src/Rada.Pipeline -- verify-quotes
```

**`analyze`** (non-deterministic; free locally, but it occupies the GPU for hours):
- selection: exactly one of `--bills <number of the main bill>…`, `--set m3` (5599 + 20 families, `AnalysisScope.M3Families`) or `--all`; speeches of the bill families of all types except `procedural`, from 25 words (`AnalysisScope`); those over 1,500 words are only counted, not sent;
- the queue: speech by speech, all `--runs` runs of one speech in a row, minus finished ones (`ok` or `invalid`) with the same cache key; speeches with identical input share one call; `--model` (default `qwen3:8b`), `--temperature` (0);
- `--dry-run` calls nothing: the number of calls and a time estimate (20 s per call if the model is fully in VRAM). On the full data of 2026-11-01: 5599, 54 calls; the M3 set at k = 3, 1,203; everything, 19,135 at k = 1 (57 speeches over 1,500 words are not sent);
- every call is written immediately; `--max-calls` and `--max-minutes` stop the run, and so do three failures in a row (with an error: Ollama is not running or the model is not loaded); the next launch continues from where it stopped;
- after the first valid response, a warning if the model is not fully in VRAM (`/api/ps`);
- `verify-quotes` runs right after `analyze` (and after a stop on a limit); both are rows in `pipeline_runs` with statistics;
- the Ollama address is `Llm:Ollama:Endpoint` (`http://localhost:11434/`), the call timeout is 15 min, no retries: a failure is recorded as `error`, and the next launch will retry it.

**`analysis-report`** and **`export-review`** (2026-11-16, no calls, section 14): by default, the pages' configuration (`Analysis:Pages`), otherwise `--model` and `--temperature`.

**`verify-quotes`** (deterministic, idempotent, no calls): for each configuration in `analysis_runs` it takes the speeches of those families, renders their input again and matches it to the runs by `input_hash`; it checks the quotes (`SpeechVerdicts`), computes the stance (`StanceTally`) and replaces the configuration's `stances` and `arguments`. Runs of speeches that have changed (a different input) are counted as `runs_of_changed_speeches` and stay in the database. So an improvement to the verification needs no repeated calls.

## 11. Quote verification (algorithms §8)

1. **The paragraph** must be one of the speech's paragraphs (`pN` within range); otherwise `rejected: no_paragraph`. Authorship is guaranteed because the model saw only one speaker's paragraphs. If the quote is found verbatim in another paragraph of **the same** speech, it is `exact` with the mark `relocated` (the authorship is the same); from another speech, always `rejected` (a v1 test).
2. **Limits:** empty → `empty`; fewer than 4 words → `too_short`; «…» / «...» inside → `ellipsis`. Over 300 characters: if the quote is verbatim, it is trimmed to the last sentence boundary within 300 characters (it stays verbatim, with the mark `trimmed`); otherwise → `too_long`. In the measurement, 5 of 9 quotes were rejected this way although they were verbatim.
3. **Normalisation with a position map:** NFC, lower case; `' ’ ʼ ‘ \`` → `'`; `« » „ “ ” "` → `"`; `– —` → `-`; whitespace is collapsed; leading and trailing «…» and punctuation are trimmed; **«проєкт» ≡ «проект»** (transcripts up to the end of 2023 write «проект», and the model "modernises" it; the length is the same, so the map does not break); **Latin look-alikes** (a, c, e, i, o, p, x, y) in words with Cyrillic → Cyrillic letters, on both sides (qwen3 writes «частina»; a Latin «i» also turns up in the transcripts).
4. **`exact`:** the normalised quote is a substring of the normalised (masked) paragraph → offsets in the masked text → offsets in `segments.text` through the masking map. The original fragment is stored.
5. **`snapped`:** Smith–Waterman on words (match +2, substitution −1, gap −1); similarity = matched words / max(|quote|, |fragment|) ≥ 0.90 and |fragment| / |quote| ∈ [0.8, 1.25]. The quote is replaced by the exact original fragment.
6. **`rejected`** otherwise (`not_found`); the argument does not reach the page and stays in the statistics.

**Tests** (`Rada.Core.Tests/Analysis`): the ported v1 tests (`exact` passes; determinism; a quote from another segment / another speech is `rejected`; an unknown paragraph is `rejected`; an invented quote is `rejected`; partial verification keeps only the good ones; an empty set of paragraphs makes everything `rejected`) and synthetic distortions: apostrophes, quotation marks, dashes, whitespace, case, a Latin «i» instead of the Cyrillic one, «проєкт» are `exact` / `snapped` (100 %); one word missing out of 13 is `snapped`; two words changed out of 8 is `rejected`; a sentence from another paragraph and 1,000 sentences from other speeches give 0 false `snapped`; a quote with `[ФРАКЦІЯ]` gets back the original name with correct offsets.

## 12. Pages and the site

**Contract** (`Rada.Core/Pages`; a change touches the pipeline, the API and the site together):

```csharp
public sealed record SpeechPage(…, SpeechAnalysisPage? Analysis);   // null: not analysed
public sealed record SpeechAnalysisPage(
    string Status,                       // ok | too_long | invalid
    StancePage? Stance,
    IReadOnlyList<ArgumentPage> Arguments,  // exact and snapped only
    QuoteCounts Quotes,                  // exact / snapped / rejected
    string Model, string PromptVersion, DateTime AnalyzedAt,
    string Source);                      // "speech_llm"
public sealed record StancePage(string Label, string Target, string Rationale, int AgreementRuns, int TotalRuns, IReadOnlyList<string> EvidenceSegmentIds);
public sealed record ArgumentPage(string Claim, string Polarity, string SegmentId, string Quote, int CharStart, int CharEnd, string Verification);
```

- `materialize` takes the analysis of one **primary configuration** (model + prompt hash + settings, from the configuration); other configurations stay in the database for E1. `provenance.quotes` counts exact / snapped / rejected.
- Size: ≈ 0.6 KB per speech; 2178 will grow by about 10 %, which fits the existing scheme with separate debate pages.
- **Site:** in a speech row, the mark «висновок моделі» ("model's conclusion"), the stance label in words («за», «проти», «за умови», «нейтрально», «неясно»: "for", "against", "conditional", "neutral", "unclear"), `3/3`, and the model and prompt version in a tooltip; under the excerpt, up to three arguments with a quote and a link to the paragraph on the speech page. On the speech page, the quoted fragments are highlighted (`<mark>` by offsets). No faction colours, as now.
- Shown before M4 behind the `Site:ShowModelConclusions` flag, **off by default** (the user's decision of 2026-10-31). The API always returns the fields.

**Implemented 2026-11-01** (stage G), with differences from the sketch above:
- `SpeechAnalysisPage(Status, Stance, Arguments, Quotes, Model, PromptVersion, AnalyzedAt, Source)` is in `SpeechPage` (the bill page) and in `SpeechText` (a speech in the API); `Status` is `ok` or `invalid` (all runs invalid); **`too_long` is not implemented**: a speech over 1,500 words is simply not analysed, and the field is `null`.
- The primary configuration is `Analysis:Pages:Model` and `Analysis:Pages:Temperature` in the pipeline settings, by default `qwen3:8b` at 0.7 (this is how the M3 set will be run). The stance is taken only while the speech text is the one its representative run read (`text_hash`).
- For the speech page, `materialize` writes the analyses separately, to the `speech_analysis_pages` table (migration 0010): the API returns ready JSON, like the other pages, and knows nothing about configurations.
- Site: the `ModelConclusion` component, with the mark «висновок моделі» (the tooltip has the model without a prefix, the prompt version and «якість ще не виміряно», "quality not yet measured"), the label in words (for `procedure` / `other_bill`, «про процедуру» / «про інше», "on procedure" / "on something else"; in debates on cancellation, «… щодо закону», "… on the law"), `k/k`, and the arguments with a quote linking to the paragraph; on the speech page also the rationale and `<mark>` by offsets (`Marks.Split` does not change a single character). With the flag on, the footer and «Про дані» ("About the data") no longer say that there are no model conclusions.
- Checked with screenshots (`tools/screenshots.cs`, 1280 / 390, light / dark) on 5599 with the T = 0 run: nothing is wider than the screen. On the full database the pages are currently built with `Analysis__Pages__Temperature=0` (54 analyses of 5599); `materialize` with the default settings will remove them until there is a run at 0.7.

## 13. Testing

- **Unit (`Rada.Core.Tests`)**: masking (self-introduction, the surname in different cases, «Голос» as a word and as a faction), normalisation with a map, quote verification (section 11), majority and agreement (ties, lowering to `unclear`), input rendering (snapshot), output validation.
- **`Rada.Analysis.Tests`** with a fake `IChatClient` (scripted responses): valid output is written; invalid, then valid gives `attempts = 2`; invalid twice gives `invalid`, with no invented data; an exception / timeout gives `error`, and the queue moves on; the budget limit stops the run; the schema from types (snapshot); a prompt change changes the hash.
- **Integration (`Rada.Pipeline.Tests`, the 5599 fixtures in Testcontainers)**: `analyze` with a fake client → `verify-quotes` → `materialize` → the page has a stance and arguments; a repeated `analyze` makes 0 calls; a repeated `debates` does not lose the analyses; the API and the site show the `speech_llm` mark, and the flag hides the conclusions on the site.
- The real model is never called in tests.

## 14. How to measure quality, throughput and cost

- **Every run** has tokens, time, cost → `report` gets a "Speech analysis" section for each configuration (done 2026-11-16): model, prompt, T, k, calls, valid on the first attempt / after repair, invalid, errors, speeches with a stance, the share of rejected quotes. The details are in the configuration report (below).
- **M3 gates:** rejected ≤ 5 %, invalid output ≤ 1 %, manual review of 5599 without gross errors. For the review there is the `export-review` command (done 2026-11-16): `eval/review/<families>-<prompt>-<model>-t<T>.csv` (families, prompt, model, temperature), one row per speech: the full text, the label, `target`, agreement, the rationale, up to three arguments of the representative run with the quote and the verification verdict, links to the site and the transcript; empty columns `correct_label`, `correct_target`, `argN_faithful` (yes / partly / no), `gross_error`, `note`. An existing file is not overwritten. How to fill it in: [`docs/en/manual-review.md`](../manual-review.md). The labelling is done by a person.
- **Cheap indicators without a gold set:** agreement of `pro` / `con` with the speaker's own vote at the same stage; the share of `unclear`; the distribution of labels by faction. This is not a measure of fairness (that needs G2), only a signal for checking.
- **Faithfulness of `claim`** is not caught by quote verification (see section 1: the model adds what was not said). In M3, manual review; in M4, labelling "the claim is supported by the quote: yes / partly / no" on a sample.
- **M4:** G2 (≥ 300 speeches) → accuracy and macro-F1, errors by faction, E1 (models), E2 (masking), E5 (k).

**Report `eval/reports/<date>-<sha>-speech-analysis-v1-<model>-t<T>.md`** (date, commit, model, temperature; AGENTS.md: a prompt change means a new report): prompt version and hash, model and settings, k, families with speech counts (read, longer than the limit, invalid only, not yet read), validity, quote verification with reasons, marks and up to 10 examples of rejections, labels × `target`, agreement, labels by stage and speech type, the match of the stance with the speaker's own vote (a cheap signal, read two ways: relative to the subject of the vote and relative to the bill), tokens and time, the M3 gates, 10 "speech → output" examples for manual evaluation. It is generated by the C# command `analysis-report` (2026-11-16; not `report`, because the report is a snapshot of a configuration, while `data-quality.md` is rebuilt every time). The model and temperature are in the name because on the same day, on the same commit, there can be reports of several configurations. Conclusions and known defects are added to section 1 of this document and to `docs/en/progress.md`, not to the generated file. The report has no distribution of labels by faction: on hundreds of speeches it is noise, and whether errors are the same across factions is measured by G2 (M4). The Python `eval/` will appear at M4.

## 15. Decisions for you

> **Decided 2026-10-31:** local models only, $0; k = 3 at T = 0.7 for the M3 set (overnight); model conclusions on the site before M4 behind the `Site:ShowModelConclusions` flag, off by default. There is no cloud provider in M3; the `IChatClient` abstraction stays, so one can be plugged in at some later point. Claude in a Claude Code session is a development assistant (code, prompt debugging, error analysis, reading small samples as a guide), but not an analyser in the pipeline: it is not to be called from code and cannot be reproduced, and the conclusions on the site must belong to the model that made them. Individual answers of the local model are not corrected by hand, only the prompt or the code, followed by a rerun. The G2 gold set is labelled by a person.
>
> **Jev (TypeSafe), considered 2026-11-01: not for now** (the user's decision). A classification model without text generation: a choice among options with probabilities and confidence, a score, or yes / no; $0.042 per 1M input tokens (the whole corpus, an estimated $2–5), 70–500 ms, cloud API only, with a key (early access). It could close `unclear` (calibrated probabilities instead of k = 3) and `procedure`; it gives no arguments or quotes; by its own documentation it reads literally and handles indirect phrasing worse, so it is unlikely to help with sarcasm; English is its main language, and Ukrainian is untested; it leans towards the first option (for neutrality, shuffle the options and average). If we come back to it: a spike on the same 92 speeches, then a second configuration in the same tables and E1 on G2.
>
> Below is the cloud estimate as it was proposed; it stays for reference.

**Cost estimate.** I cannot count Claude tokens without a key (the free `count_tokens` needs a key), so I take the qwen3 tokens from the measurement as a proxy: ≈ 1,000 tokens for the prompt and framing + ≈ 3.1 tokens per Ukrainian word, output ≈ 550 tokens. The error for a different tokeniser is up to ±30 %. Before every paid run, `--dry-run` and `count_tokens` on 20 speeches will refine the figure.

| Model (price per 1M tokens, input / output) | M3 set, k = 3 (1,263 calls) | Full pass, k = 3 (≈ 60 thousand calls) | The same through Batches (−50 %) |
|---|---|---|---|
| Claude Haiku 5.5 ($0.10 / $0.50) | ≈ $0.6 | ≈ $26 | ≈ $13 |
| Claude Sonnet 5.5 ($2 / $10) | ≈ $11 | ≈ $510 | ≈ $255 |
| Claude Opus 5.5 ($4 / $20; thinking cannot be turned off) | ≈ $22+ | ≈ $1,000+ | ≈ $500+ |
| qwen3:8b locally (23 s per call) | $0, ≈ 8 GPU hours | $0, ≈ 16 GPU days | — |

Claude prices are from the Anthropic reference (snapshot of 2026-10-06). OpenAI and Google prices I found only in third-party reviews, and they contradict each other (e.g., GPT-5.4 nano $0.20 / $1.25; Gemini 3.1 Flash-Lite $0.25 / $1.50); before choosing, they need to be checked against the official pages.

1. **Cloud provider and model.** I recommend running **both Claude Haiku 5.5 and Claude Sonnet 5.5** on the M3 set at k = 3 in M3 (≈ $12 together), and choosing the main model for the full pass at M4 by accuracy on G2 (as planned in roadmap §3, item 1, and evaluation E1). Why Claude: verified prices, an official .NET SDK with `IChatClient`, structured output by schema, Batches −50 %. A caveat: I am a Claude model, so the recommendation may be biased; for a fair E1 it is worth adding one non-Anthropic model (Gemini Flash-Lite or GPT nano / mini), which is one more key.
2. **M3 budget:** a limit of **$20** (≈ $12 expected), every paid launch only after your "yes" with `--dry-run`. The budget of the full pass after M4.
3. **k:** **3** for the M3 set and the main pass, **5** for the evaluation subsample at M4 (E5).
4. **Showing model conclusions on the site before M4:** I recommend **showing** them with an explicit mark «висновок моделі · якість ще не виміряно» ("model's conclusion · quality not yet measured") and the model / prompt version, behind the `Site:ShowModelConclusions` flag; for any public deployment before M4, turn it off. No publication is planned before M7, so this is safe for now.
5. **Start with a local model** for prompt debugging: yes, it is free (step 4 in section 16); but do not show its conclusions on the site, and section 1 shows why.

**What I decided myself** (say so if you disagree): the prompt is in Ukrainian; arguments are generated before the stance; `target` has no separate `amendment` (the input names the subject of the stance); a quote found in another paragraph of the same speech is accepted with the mark `relocated`; speeches over 1,500 words are skipped in v1; the analysis tables have no FK to `speeches` / `segments`.

## 16. Order of work (commits)

0. ✅ **Prompt v1**, one edit at a time on the quick test (section 5), in the spike; $0, ≈ 15–20 min per edit (2026-10-31: ≈ 25 min, the model not fully in VRAM).
1. ✅ **Attaching speeches to amendments** in `debates` (the defect from section 1): a reporter presenting the next amendment is attached to it, not to the previous one. Tests on the 5599 fixtures, recomputed on the full data.
2. ✅ `Rada.Core/Analysis`: normalisation, quote verification, masking, the final stance, with tests (no packages or models).
3. ✅ Migration 0009 and `AnalysisStore`, with integration tests (2026-11-01).
4. ✅ `Rada.Analysis`: prompt v1, the contract, `SpeechAnalyzer` with a fake client (2026-11-01). The call limit is in `analyze`.
5. ✅ The `analyze` (Ollama) and `verify-quotes` commands (2026-11-01); the 5599 run on qwen3:8b is in section 1.
6. Pages, API, the site behind the flag; screenshots.
7. The M3 set (421 speeches, k = 3) overnight; `report`, a report in `eval/reports/`, updates to `docs/en/running.md`, `docs/en/roadmap.md` and `docs/en/progress.md`.
