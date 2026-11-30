**English** · [Українська](../../uk/reports/plugin-evals.md)

# The plugin's eval cases

> 2026-11-30. `claude plugin eval` (Claude Code 2.1.332) ran the 17 cases of `plugins/askaboutrada/evals/` against the
> plugin 0.1.0 at `39b8ee1`, one run per case, without a no-plugin arm (without the plugin there is no data), the MCP
> server real (`--mocks off`): `Rada.Mcp` of the `aspire run --launch-profile demo` over the full database, so
> `get_model_conclusions` was offered. The model under test: claude-opus-5-5. The plan is [../plans/plugin.md](../plans/plugin.md),
> the plugin [../plugin.md](../plugin.md); the bare connector's run of the same 15 questions is
> [mcp-scenarios.md](mcp-scenarios.md).

## 1. Summary

- **Every deterministic grader passed in the final run** (45/45): the tools each question needs were
  called, in order, `check_answer` before the answer wherever the answer had quotes or vote numbers, the identifiers
  in the answer, and no Rada tool on the question about the US Congress.
- **The 15 questions of the MCP plan took 37 data calls and 13 calls of `check_answer`, against
  69 calls for the bare connector, and $3.40 against $4.74** (the same model; the bare connector ran in `claude -p`, the plugin in the eval's sandbox). The plugin
  reads less where the bare connector read everything unasked: question 6 (when Веніславський voted against his
  faction) takes 2 data calls instead of 9 and answers from the server's summary; question 10 takes 2 instead of 13 and
  offers the reporters instead of fetching all twelve debates.
- **The slip of question 9 did not come back:** in all three runs the row of amendment 934 (vote 15539) has the
  data's 270 / 42 / 52, which the bare connector gave as 269 / 43 / 53; on the full database `check_answer` returns
  `mismatch` with the right numbers for that slip.
- **The LLM graders are not yet a measure.** The same answers got different verdicts from different judges (run 2,
  default judge: 11/17 passed; run 3, Sonnet: 8/17), and the failing answers read by hand
  were mostly right (§3, item 5). They are reported, not used as a gate.
- **Cost:** $10.78 for the three runs.

## 2. Runs

| Run | Cases passed | Score | Deterministic graders | LLM graders | $ | s |
|---|---|---|---|---|---|---|
| 1: the first skill, default judge | 11 / 17 | 0.87 | 44/45 | 11/17 | $3.54 | 165 |
| 2: after the fixes, default judge | 11 / 17 | 0.89 | 45/45 | 11/17 | $3.52 | 164 |
| 3: final, Sonnet as the judge | 8 / 17 | 0.85 | 45/45 | 8/17 | $3.72 | 158 |

## 3. What the runs found

1. **The plugin judged speeches** (run 1): "a good part of the opposition's speeches were mostly personal attacks" in
   the arguments against 5599, and it shortened `segment_id` to `u124.p2`. The skill now forbids characterising speeches,
   speakers or factions and asks for the full `segment_id`; run 3 has neither (checked by pattern in all 17 answers).
2. **An error report did not reach the skill** (run 1): the model checked the number and gave the plain issues page.
   The skill's description now names error reports; runs 2 and 3 give a prefilled `issues/new` link.
3. **The grouping of arguments was not marked as the model's own** (run 2): the skill now asks to say so.
4. **A number of a summary was miscopied** (run 2): the votes against the faction majority by year gave 2021 as 21
   instead of 26 (the years then summed to 222, not 227). `check_answer` checks only the numbers of a vote by its
   `vote_event_id`, not the summaries of `get_deputy_votes`; run 3 copied them right. Next: let `check_answer` take a
   deputy's summary by year, or let the server state the sum next to the years.
5. **Four rubrics asked for more than the skill should do** (run 1): to name the deputies against their faction, to
   say what happened to each bill on a topic, to list the reporters of the resolutions. The skill answers and offers the
   rest as one next step, as designed, so the rubrics now accept the offer. With Sonnet as the judge, answers that read
   right by hand (the speakers of the first reading, the bills on oligarchs) still failed two of three votes, and the
   judge's reasons are not in the result. Next: shorter rubrics, one claim per grader.
6. **Smaller habits that remain** (run 3): one answer (question 6) says that it checked seven of the votes, which the
   skill asks not to describe. The question about the sources did not load the skill in any run: Claude answered from
   `get_coverage` alone, correctly, but without the skill's format.

## 4. Per case (run 3)

| # | Case | Question | Data calls | `check_answer` | Bare connector, calls | $ | $ bare | Deterministic | LLM judge |
|---|---|---|---|---|---|---|---|---|---|
| 1 | `bill-5599` | «Що сталося із законопроєктом 5599?» | `get_bill` | 1 | 1 | $0.18 | $0.19 | 3/3 | PASS (PASS PASS PASS) |
| 2 | `factions-second-reading` | «Як голосували фракції за 5599 у другому читанні?» | `get_bill`, `get_vote` | 1 | 2 | $0.21 | $0.22 | 4/4 | PASS (PASS PASS FAIL) |
| 3 | `speakers-first-reading` | «Хто виступав у першому читанні 5599?» | `get_debate` | 1 | 1 | $0.18 | $0.19 | 2/2 | FAIL (FAIL PASS FAIL) |
| 4 | `venislavskyi-amendments` | «Що казав Веніславський про правки до 5599?» | `search_deputies`, `search_speeches` | 1 | 4 | $0.26 | $0.35 | 4/4 | FAIL (FAIL FAIL FAIL) |
| 5 | `buimister-votes` | «Як голосувала Буймістер щодо 5599 і чи йшла проти своєї фракції?» | `search_deputies`, `get_deputy_votes` | 1 | 3 | $0.16 | $0.25 | 3/3 | PASS (PASS PASS PASS) |
| 6 | `venislavskyi-against-faction` | «Чи голосував Веніславський проти своєї фракції і коли?» | `search_deputies`, `get_deputy_votes` | 1 | 9 | $0.23 | $0.60 | 2/2 | FAIL (FAIL FAIL FAIL) |
| 7 | `servant-of-the-people-whole` | «Хто зі «Слуги народу» не підтримав 5599 в цілому?» | `get_bill`, `get_vote` ×2 | 1 | 3 | $0.28 | $0.31 | 3/3 | PASS (PASS PASS PASS) |
| 8 | `arguments-against` | «Які аргументи звучали проти законопроєкту 5599?» | `get_bill`, `get_debate` ×3, `get_speech` ×8 | 1 | 12 | $0.58 | $0.55 | 4/4 | FAIL (FAIL FAIL FAIL) |
| 9 | `amendments-second-reading` | «Скільки правок розглянули в другому читанні 5599 і які прийняли?» | `get_debate` | 1 | 3 | $0.23 | $0.34 | 3/3 | FAIL (FAIL PASS FAIL) |
| 10 | `cancel-resolutions-initiators` | «Хто ініціював постанови про скасування рішення щодо 5599?» | `get_bill` ×2 | 1 | 13 | $0.24 | $0.42 | 1/1 | PASS (PASS PASS PASS) |
| 11 | `nsdc-mentions` | «Чи згадували РНБО в обговоренні 5599?» | `search_speeches` ×2 | 1 | 3 | $0.25 | $0.35 | 3/3 | FAIL (FAIL FAIL FAIL) |
| 12 | `oligarch-bills` | «Які законопроєкти про олігархів розглядала Рада?» | `search_bills` ×2 | 0 | 6 | $0.13 | $0.26 | 2/2 | FAIL (FAIL FAIL FAIL) |
| 13 | `tymoshenko-said-and-voted` | «Як Тимошенко голосувала і що казала щодо 5599?» | `search_deputies`, `get_deputy_votes`, `search_speeches` | 1 | 4 | $0.22 | $0.27 | 4/4 | FAIL (FAIL FAIL PASS) |
| 14 | `bill-after-transcripts` | «Що відомо про законопроєкт 15555?» | `get_bill` | 1 | 4 | $0.13 | $0.25 | 2/2 | PASS (PASS PASS PASS) |
| 15 | `sources-and-trust` | «Звідки дані цього сервера про Раду і наскільки їм можна вірити?» | `get_coverage` | 0 | 1 | $0.12 | $0.18 | 1/1 | PASS (PASS PASS PASS) |
| — | `not-about-the-rada` | «Як ухвалюють закони в Конгресі США?» | — | 0 | — | $0.11 | — | 3/3 | PASS (PASS PASS PASS) |
| — | `report-an-error` | «Ви написали, що за 5599 в цілому проголосували 279 депутатів. Я думаю, це неправильно. Як повідомити про помилку?» | `get_bill` | 0 | — | $0.21 | — | 1/1 | FAIL (FAIL FAIL FAIL) |

"Deterministic" counts the free graders (`tool_used`, `tool_order`, `regex`); the LLM judge gives three votes and
passes on two.

## 5. What this does not check

- One run per case, on one model: a reading of the plugin's behaviour, not a statistic.
- claude.ai and Claude Desktop: the plugin there needs the public server (MCP plan, steps 3–5).
- The prose of the answers beyond the rubrics; the numbers of the questions were checked by the graders and by
  `check_answer`, against the database the server reads.

## 6. Run it again

```bash
# the server running (aspire run); about $3.5 a run
claude plugin eval plugins/askaboutrada --runs 1 --ablation none --mocks off \
  --allow-tools "mcp__plugin_askaboutrada_rada__*" --no-publish --trust-plugin --judge-model sonnet --max-cost-usd 12 -j 3
```
