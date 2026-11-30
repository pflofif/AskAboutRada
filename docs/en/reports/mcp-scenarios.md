**English** · [Українська](../../uk/reports/mcp-scenarios.md)

# MCP scenarios in Claude Code

> 2026-11-28/29. Claude Code 2.1.327 (`claude -p`, the account's default model, Opus 5.5) was asked the 15 questions of
> [the MCP plan](../plans/mcp.md) §8.2 in Ukrainian, one fresh session per question, with only the local server
> connected (`--strict-mcp-config`; every other tool switched off). The server: `Rada.Mcp` in Release over the full
> database at `http://localhost:5300/mcp`, Development limits, the model's conclusions not served. Questions 1–5 ran on
> commit `402bc96`, 6–15 on `4735e42`, which adds only the summary of a deputy's votes against the faction majority
> (§3, item 4), and question 9 again on `a34590f` (§3, item 5). The numbers in the answers were compared with the database by queries; the last column says what was
> checked. The answers themselves are Claude's, in Ukrainian, as it wrote them (§5).

## 1. Summary

- **15 questions, 69 MCP calls, 0 of them failed.** The largest answer the model got was 24,097 bytes,
  under the budget of 24,576.
- **3 questions took one call, 8 at most three** (the plan's target is three). The others asked Claude to read or
  to be complete, and it chose to be: it read the speeches in full (4, 8, 13), went through every case (6, every
  resolution in 10), tried more search words (12), or opened the debate and the vote behind a bill (14). The plan's
  §8.2 counted the fewest calls that answer; Claude, asked a broad question, reads more.
- **Claude Code showed the model one copy of each answer:** the size of every tool result equals the text the server
  wrote, so the same JSON in the text block and in `structuredContent` did not double the tokens.
- **Every session began with `ToolSearch`:** Claude Code loads the schemas of MCP tools on demand, and the descriptions
  were enough for it to pick the right tool from the first call.
- **Cost:** $4.74 in all, as Claude Code estimated it for the model of the account.

## 2. Per question

| # | Question | MCP calls | Calls | Bytes to the model (largest) | Turns | s | $ | Checked against the database |
|---|---|---|---|---|---|---|---|---|
| 1 | «Що сталося із законопроєктом 5599?» | `get_bill(number="5599")` | 1 | 12,614 (12,614) | 3 | 19 | 0.19 | R1 275/39/19/8/81 (14273), R2 279/54/27/19/43 (15540), the 12 resolutions to cancel 67–86 for and 176–209 abstained (15916–15927), status of 2021-11-08: all as in the database |
| 2 | «Як голосували фракції за 5599 у другому читанні?» | `get_bill(number="5599")`<br>`get_vote(vote_event_id=15540)` | 2 | 16,425 (12,614) | 4 | 17 | 0.22 | the result of 15540 and of each faction, and the 18 deputies against their faction's majority by name: as in the database |
| 3 | «Хто виступав у першому читанні 5599?» | `get_debate(number="5599", stage="R1")` | 1 | 7,618 (7,618) | 3 | 19 | 0.19 | 8 speakers in order, their factions at the time, their own votes in 14273, the 4 votes of the debate: as on the page |
| 4 | «Що казав Веніславський про правки до 5599?» | `search_deputies(query="Веніславський")`<br>`get_bill(number="5599")`<br>`search_speeches(bill="5599", speaker_rada_id=285)`<br>`search_speeches(bill="5599", speaker_rada_id=285, cursor="13")` | 4 | 41,743 (20,732) | 6 | 38 | 0.35 | the 13 committee amendments and the amendments each carried; the quotes, by segment_id: verbatim |
| 5 | «Як голосувала Буймістер щодо 5599 і чи йшла проти своєї фракції?» | `search_deputies(query="Буймістер")`<br>`get_bill(number="5599")`<br>`get_deputy_votes(rada_id=200, bill="5599", deciding_only=true)` | 3 | 15,825 (12,614) | 5 | 32 | 0.25 | against in 14273 and 15540 while in «Слуга народу» (231 of 233 and 229 of 234 for), absent at the 12 resolutions: as in the database |
| 6 | «Чи голосував Веніславський проти своєї фракції і коли?» | `search_deputies(query="Веніславський")`<br>`get_deputy_votes(rada_id=285, against_faction_majority=true, limit=50)`<br>`get_coverage()`<br>`get_deputy_votes(rada_id=285, against_faction_majority=true, deciding_only=true, limit=50)`<br>`get_deputy(rada_id=285)`<br>`get_deputy_votes(rada_id=285, against_faction_majority=true, deciding_only=true, limit=50, cursor="50")`<br>`get_deputy_votes(rada_id=285, against_faction_majority=true, deciding_only=true, limit=50, cursor="100")`<br>`get_deputy_votes(rada_id=285, against_faction_majority=true, deciding_only=true, limit=50, cursor="150")`<br>`get_deputy_votes(rada_id=285, against_faction_majority=true, deciding_only=true, limit=50, cursor="200")` | 9 | 110,524 (24,097) | 11 | 73 | 0.60 | 227 of 5137 deciding votes, 1036 of 20,878 in all, by year; 7 cases checked (6107, 7116, 8071, 20970, 21236, 24252, 35475: the choice, the faction's for of present): as in the database |
| 7 | «Хто зі «Слуги народу» не підтримав 5599 в цілому?» | `get_bill(number="5599")`<br>`get_vote(vote_event_id=15540, deputies="all", faction="Слуга народу")`<br>`get_vote(vote_event_id=15540, deputies="all", faction="Слуга народу", cursor="184")` | 3 | 42,465 (20,682) | 5 | 27 | 0.31 | 1 against, 4 not voting, 10 absent in «Слуга народу» (15540), by name: as in the database; the doubt about Ткаченко comes from Claude's memory and is wrong (§3, item 3) |
| 8 | «Які аргументи звучали проти законопроєкту 5599?» | `get_bill(number="5599")`<br>`get_debate(question_id=20210701183)`<br>`get_debate(question_id=202110195)`<br>`get_debate(question_id=202109232)`<br>`get_speech(speech_id="20210701183:20210701:ЮліяВолодимирівнаТимошенко.1960:0")`<br>`get_speech(speech_id="20210701183:20210701:СергійІвановичРахманін.1969:0")`<br>`get_speech(speech_id="20210701183:20210701:ГеоБагратовичЛерос.1989:0")`<br>`get_speech(speech_id="202109232:20210923:ІринаВолодимирівнаГеращенко.1971:0")`<br>`get_speech(speech_id="202109232:20210923:СергійВолодимировичВласенко.1967:0")`<br>`get_speech(speech_id="202109232:20210923:ОлександрСергійовичКолтунович.1987:0")`<br>`get_speech(speech_id="202110195:20211019:ОлександрСергійовичКолтунович.1987:0")`<br>`get_speech(speech_id="202110195:20211019:ЯрославІвановичЖелезняк.1989:0")` | 12 | 92,465 (21,623) | 14 | 67 | 0.55 | 10 quotes checked by segment_id: all verbatim; the votes of 14273, 15540 and 15916 by faction: as in the database |
| 9 | «Скільки правок розглянули в другому читанні 5599 і які прийняли?» | `get_bill(number="5599")`<br>`get_debate(question_id=202109232)`<br>`get_debate(question_id=202109232, cursor="24.17")` | 3 | 39,158 (22,189) | 5 | 38 | 0.34 | the 13 amendment votes (15527–15539), all adopted: as in the database, except the row of amendment 934, which repeats the numbers of 15537 (269/43/53; the database has 270/42/52): Claude's slip in copying. The quote now carries its segment_id (`a34590f`; §3, item 5) |
| 10 | «Хто ініціював постанови про скасування рішення щодо 5599?» | `get_bill(number="5599")`<br>`get_bill(number="5599-П")`<br>`get_debate(question_id=202110196)`<br>`get_debate(question_id=202110195)`<br>`get_debate(question_id=202110197)`<br>`get_debate(question_id=202110199)`<br>`get_debate(question_id=2021101910)`<br>`get_debate(question_id=2021101911)`<br>`get_debate(question_id=2021101912)`<br>`get_debate(question_id=2021101913)`<br>`get_debate(question_id=2021101914)`<br>`get_debate(question_id=2021101915)`<br>`get_debate(question_id=2021101916)` | 13 | 58,373 (12,614) | 16 | 37 | 0.42 | the authors are not in the data, and the answer says so; the reporter of each resolution: as in the database, except that 5599-П had two reporters (Геращенко and В'ятрович) and the answer names one |
| 11 | «Чи згадували РНБО в обговоренні 5599?» | `search_speeches(bill="5599", query="РНБО")`<br>`search_speeches(bill="5599", query="національної безпеки")`<br>`get_bill(number="5599")` | 3 | 47,229 (19,796) | 5 | 42 | 0.35 | 14 paragraphs in 9 speeches; 9 quotes checked by segment_id: all verbatim |
| 12 | «Які законопроєкти про олігархів розглядала Рада?» | `search_bills(query="олігарх", limit=10)`<br>`search_bills(query="надмірного впливу", limit=10)`<br>`get_bill(number="5599")`<br>`get_bill(number="9419")`<br>`search_bills(query="значну економічну або політичну вагу", limit=10)`<br>`search_bills(query="деолігарх", limit=10)` | 6 | 19,261 (12,614) | 8 | 33 | 0.26 | the two families with «олігарх» in the title (5599, 9419): as in the database; 9419-1 291/0/1 (24066) |
| 13 | «Як Тимошенко голосувала і що казала щодо 5599?» | `search_deputies(query="Тимошенко", limit=10)`<br>`get_bill(number="5599")`<br>`get_deputy_votes(rada_id=362, bill="5599", deciding_only=true)`<br>`search_speeches(bill="5599", speaker_rada_id=362)` | 4 | 19,162 (12,614) | 6 | 29 | 0.27 | abstained in 14273 and 15540, for all 12 resolutions to cancel (15916–15927), «Батьківщина» 0 of 17 and 0 of 22 for: as in the database; her only speech, 5 quotes by segment_id: verbatim |
| 14 | «Що відомо про законопроєкт 15555?» | `get_bill(number="15555")`<br>`get_coverage()`<br>`get_debate(question_id=202610135)`<br>`get_vote(vote_event_id=35771)` | 4 | 11,170 (5,965) | 7 | 30 | 0.25 | votes only, after the transcripts end; the three votes of 2026-10-13 (35769–35771) and the faction breakdown of 35771: as in the database; the register's card is missing in this snapshot, and the answer says so |
| 15 | «Звідки дані цього сервера про Раду і наскільки їм можна вірити?» | `get_coverage()` | 1 | 1,881 (1,881) | 3 | 29 | 0.18 | sources, versions, periods, counts, the rules of factions and of the faction majority, the model's conclusions not served: as get_coverage gives them; the advice to check against the official site is Claude's |

## 3. What it found

1. **Claude Code rejected the first version.** Asked question 1 before `402bc96`, it failed both calls: "Structured
   content does not match the tool's output schema". The schema the SDK derived from the answer types had camelCase
   names and required every field; the answers are snake_case and leave absent fields out. The tools now declare no
   output schema ([../mcp.md](../mcp.md) §4). The SDK's own client, which the end-to-end tests use, does not validate
   structured content, so only a real client could show it. Without data, Claude answered from memory and said so.
2. **The facts were read as they are meant.** `for_means` on the resolutions to cancel ("for" is a vote against the
   law), the faction at the moment of the vote (Buimister: "Слуга народу" then, non-affiliated now), absent deputies not
   counted against the faction, `vote_event_id` and `segment_id` with the claims, the transcript and the bill card as
   sources, and the transcripts' end on 2023-11-10.
3. **Claude doubted the data from memory, and said it as a doubt.** In question 7 it asked to check Ткаченко Олександр
   Михайлович, absent from the vote of 2021-09-23, because "he became the minister of culture in 2020". The database
   has two namesakes: Ткаченко Олександр Михайлович (`rada_id` 118, born 1984, a deputy of the whole convocation) and
   the minister, Ткаченко Олександр Владиславович (`rada_id` 209, born 1966, mandate ended 2020-06-04). The data is
   right; Claude's memory mixed them up, and it did not present that as a fact.
4. **"When" made Claude read every case.** For question 6 the first version made Claude page through all 227 deciding
   votes against the faction majority: 8 calls, 98,354 bytes, 72 s, $0.59. After
   `227be26` the first page also counts them by year and by bill; asked again, Claude still read every page to list
   each case: 9 calls, 110,524 bytes, 73 s, $0.60. (The numbers of the first run were read from its log
   before the overlap of item 7 wrote into it.) The summary serves a short answer; a
   thorough model reads on.
5. **A quote from an excerpt had no paragraph to cite.** In question 9 Claude quoted the excerpt of a speech from
   `get_debate` and gave the speech's `speech_id` as the `segment_id`: the row had no paragraph id. After `a34590f`
   each row carries `excerpt_segment_id`, and asked again, Claude cited `ParlaMint-UA_2021-09-23-m0.u50.p1`. The same
   answer copied one row of its table wrongly (amendment 934 got the numbers of 794): a model's slip that the data
   cannot prevent, and the reason the numbers are checked.
6. **Without the model's conclusions, Claude read the speeches itself.** For question 8 (arguments against) the server
   offered no `get_model_conclusions`; Claude took the debates, read the opponents' speeches in full with `get_speech`,
   quoted them with `segment_id`, set the votes of the same people beside their words, and said which speeches it had
   not read.
7. **One run went wrong on our side and is not counted.** The first batch fed the questions file to `claude -p` through
   stdin by mistake, so several sessions got every question at once. They answered all of them correctly, about
   20 calls and $0.77 each, with no failed call; the table above has only the clean runs, one question per session.

## 4. What this does not check

- claude.ai, Claude Desktop and the Messages API: they need the public URL of the plan's steps 3–5.
- Every sentence of every answer: checked are the numbers, identifiers, names, dates and quotes named in the last column
  of §2. The prose around them is Claude's.
- Another model: the account's default model answered; a smaller one may call more or read less.

## 5. The answers

The final answer to each question, as Claude Code wrote it (Ukrainian, model output), is kept once, outside the documentation: [eval/mcp-scenarios/2026-11-28-answers.md](../../../eval/mcp-scenarios/2026-11-28-answers.md).
